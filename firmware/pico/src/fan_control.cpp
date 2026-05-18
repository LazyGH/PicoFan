#include "fan_control.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "config.h"
#include "pwm_outputs.h"

struct CurvePoint {
    float temp;
    uint8_t duty;
};

struct FanConfig {
    CurvePoint points[8];
    uint8_t count;
    float hysteresis_c;
    uint8_t min_duty;
    uint8_t max_duty;
    bool source_gpu;
    bool include_motherboard;
};

static FanConfig g_cpu_config = {{{35, 25}, {50, 40}, {70, 70}, {85, 100}}, 4, 2.0f, 25, 100, false, true};
static FanConfig g_case_config = {{{35, 25}, {50, 45}, {70, 75}, {85, 100}}, 4, 2.0f, 25, 100, true, true};
static FanTelemetry g_telemetry;
static bool g_have_telemetry = false;
static uint32_t g_last_rx_ms = 0;
static uint32_t g_last_tick_ms = 0;
static uint8_t g_cpu_duty = BOOT_DUTY_PERCENT;
static uint8_t g_case_duty = BOOT_DUTY_PERCENT;
static float g_last_cpu_source = 0;
static float g_last_case_source = 0;
static bool g_have_cpu_source = false;
static bool g_have_case_source = false;
static FanControlState g_state = FanControlState::BootFallback;
static char g_config_id[40] = "compiled-default";
static int g_last_error = 0;
static uint32_t g_usb_timeout_ms = USB_TIMEOUT_MS;
static uint8_t g_boot_duty = BOOT_DUTY_PERCENT;
static uint8_t g_timeout_duty = USB_TIMEOUT_DUTY_PERCENT;
static uint8_t g_sensor_failure_duty = SENSOR_FAILURE_DUTY_PERCENT;
static uint8_t g_overtemp_duty = OVERTEMP_DUTY_PERCENT;
static uint8_t g_max_pwm_step_percent_per_second = MAX_PWM_STEP_PERCENT_PER_SECOND;

static bool reject_config(int error) {
    g_state = FanControlState::ConfigRejected;
    g_last_error = error;
    return false;
}

static int base64url_value(char c) {
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    if (c == '-') return 62;
    if (c == '_') return 63;
    return -1;
}

static bool decode_base64url(const char* input, char* output, size_t output_len) {
    uint32_t buffer = 0;
    int bits = 0;
    size_t out_index = 0;
    for (const char* p = input; *p; ++p) {
        if (*p == '=') {
            break;
        }
        int value = base64url_value(*p);
        if (value < 0) {
            return false;
        }
        buffer = (buffer << 6u) | static_cast<uint32_t>(value);
        bits += 6;
        if (bits >= 8) {
            bits -= 8;
            if (out_index + 1 >= output_len) {
                return false;
            }
            output[out_index++] = static_cast<char>((buffer >> bits) & 0xFFu);
        }
    }
    output[out_index] = '\0';
    return true;
}

static float parse_float(const char* text, float fallback) {
    char* end = nullptr;
    float value = strtof(text, &end);
    return (end == text || *end != '\0') ? fallback : value;
}

static uint32_t parse_u32_default(const char* text, uint32_t fallback) {
    char* end = nullptr;
    unsigned long value = strtoul(text, &end, 10);
    return (end == text || *end != '\0') ? fallback : static_cast<uint32_t>(value);
}

static uint8_t parse_percent(const char* text, uint8_t fallback) {
    uint32_t value = parse_u32_default(text, fallback);
    return value > 100 ? fallback : static_cast<uint8_t>(value);
}

static void parse_source(const char* text, FanConfig* config, bool default_gpu) {
    bool has_gpu = strstr(text, "gpu") != nullptr;
    bool has_cpu = strstr(text, "cpu") != nullptr;
    bool has_motherboard = strstr(text, "motherboard") != nullptr;
    config->source_gpu = has_gpu ? true : (has_cpu ? false : default_gpu);
    config->include_motherboard = has_motherboard;
}

static bool parse_curve(const char* text, FanConfig* config) {
    char buffer[192];
    snprintf(buffer, sizeof(buffer), "%s", text);

    CurvePoint points[8]{};
    uint8_t count = 0;
    char* save = nullptr;
    for (char* part = strtok_r(buffer, ";", &save); part && count < 8; part = strtok_r(nullptr, ";", &save)) {
        char* comma = strchr(part, ',');
        if (!comma) {
            return false;
        }
        *comma = '\0';
        float temp = parse_float(part, 999.0f);
        uint8_t duty = parse_percent(comma + 1, 255);
        if (temp < -20.0f || temp > 120.0f || duty > 100) {
            return false;
        }
        if (count > 0 && temp <= points[count - 1].temp) {
            return false;
        }
        points[count++] = {temp, duty};
    }

    if (count < 2) {
        return false;
    }
    memcpy(config->points, points, sizeof(points));
    config->count = count;
    return true;
}

static bool validate_fan(const FanConfig& config) {
    if (config.count < 2 || config.min_duty > config.max_duty || config.max_duty > 100) {
        return false;
    }
    for (uint8_t i = 1; i < config.count; ++i) {
        if (config.points[i].temp <= config.points[i - 1].temp || config.points[i].duty > 100) {
            return false;
        }
    }
    return true;
}

static uint8_t evaluate_curve(const FanConfig& config, float temp) {
    if (config.count == 0) return config.max_duty;
    if (temp <= config.points[0].temp) return config.points[0].duty;
    for (uint8_t i = 1; i < config.count; ++i) {
        const CurvePoint& lo = config.points[i - 1];
        const CurvePoint& hi = config.points[i];
        if (temp <= hi.temp) {
            float ratio = (temp - lo.temp) / (hi.temp - lo.temp);
            int duty = static_cast<int>(roundf(static_cast<float>(lo.duty) + (static_cast<float>(hi.duty - lo.duty) * ratio)));
            return static_cast<uint8_t>(duty < 0 ? 0 : (duty > 100 ? 100 : duty));
        }
    }
    return config.points[config.count - 1].duty;
}

static bool source_value(const FanConfig& config, float* value) {
    bool found = false;
    float max_value = -1000.0f;
    if (config.source_gpu) {
        if (g_telemetry.has_gpu) {
            max_value = g_telemetry.gpu;
            found = true;
        }
    } else {
        if (g_telemetry.has_cpu) {
            max_value = g_telemetry.cpu;
            found = true;
        }
    }
    if (config.include_motherboard && g_telemetry.has_motherboard && (!found || g_telemetry.motherboard > max_value)) {
        max_value = g_telemetry.motherboard;
        found = true;
    }
    *value = max_value;
    return found;
}

static bool overtemp() {
    return (g_telemetry.has_cpu && g_telemetry.cpu >= CPU_OVERTEMP_C) ||
           (g_telemetry.has_gpu && g_telemetry.gpu >= GPU_OVERTEMP_C) ||
           (g_telemetry.has_motherboard && g_telemetry.motherboard >= MOTHERBOARD_OVERTEMP_C);
}

static uint8_t clamp_duty(uint8_t duty, const FanConfig& config) {
    if (duty < config.min_duty) return config.min_duty;
    if (duty > config.max_duty) return config.max_duty;
    return duty;
}

static uint8_t apply_hysteresis(uint8_t proposed, float source, float* last_source, bool* have_source, uint8_t last_duty, float hysteresis_c) {
    if (*have_source && fabsf(source - *last_source) < hysteresis_c && proposed != last_duty) {
        return last_duty;
    }
    *last_source = source;
    *have_source = true;
    return proposed;
}

static uint8_t apply_ramp(uint8_t previous, uint8_t target, uint32_t elapsed_ms) {
    uint32_t max_change = (g_max_pwm_step_percent_per_second * elapsed_ms) / 1000u;
    if (max_change < 1) max_change = 1;
    if (target > previous) {
        uint8_t delta = target - previous;
        return previous + (delta > max_change ? static_cast<uint8_t>(max_change) : delta);
    }
    uint8_t delta = previous - target;
    return previous - (delta > max_change ? static_cast<uint8_t>(max_change) : delta);
}

void fan_control_init() {
    g_state = FanControlState::BootFallback;
    g_cpu_duty = g_boot_duty;
    g_case_duty = g_boot_duty;
    pwm_outputs_set_all(g_boot_duty);
}

void fan_control_load_config_id(const char* config_id) {
    if (config_id && config_id[0]) {
        snprintf(g_config_id, sizeof(g_config_id), "%s", config_id);
    }
}

bool fan_control_apply_config_payload(const char* config_id, const char* payload) {
    if (!config_id || !payload || strlen(payload) == 0 || strlen(payload) > MAX_CONFIG_PAYLOAD) {
        g_state = FanControlState::ConfigRejected;
        g_last_error = 30;
        return false;
    }

    char decoded[MAX_CONFIG_PAYLOAD + 1];
    if (!decode_base64url(payload, decoded, sizeof(decoded))) {
        g_state = FanControlState::ConfigRejected;
        g_last_error = 31;
        return false;
    }

    FanConfig cpu_candidate = g_cpu_config;
    FanConfig case_candidate = g_case_config;
    uint32_t usb_timeout_candidate = g_usb_timeout_ms;
    uint8_t boot_candidate = g_boot_duty;
    uint8_t timeout_candidate = g_timeout_duty;
    uint8_t sensor_failure_candidate = g_sensor_failure_duty;
    uint8_t overtemp_candidate = g_overtemp_duty;
    uint8_t ramp_candidate = g_max_pwm_step_percent_per_second;

    char* save = nullptr;
    for (char* line = strtok_r(decoded, "\n", &save); line; line = strtok_r(nullptr, "\n", &save)) {
        char* equals = strchr(line, '=');
        if (!equals) {
            continue;
        }
        *equals = '\0';
        const char* key = line;
        const char* value = equals + 1;
        if (strcmp(key, "cpu.source") == 0) parse_source(value, &cpu_candidate, false);
        else if (strcmp(key, "case.source") == 0) parse_source(value, &case_candidate, true);
        else if (strcmp(key, "cpu.curve") == 0 && !parse_curve(value, &cpu_candidate)) return reject_config(32);
        else if (strcmp(key, "case.curve") == 0 && !parse_curve(value, &case_candidate)) return reject_config(33);
        else if (strcmp(key, "cpu.hysteresis") == 0) cpu_candidate.hysteresis_c = parse_float(value, cpu_candidate.hysteresis_c);
        else if (strcmp(key, "case.hysteresis") == 0) case_candidate.hysteresis_c = parse_float(value, case_candidate.hysteresis_c);
        else if (strcmp(key, "cpu.min") == 0) cpu_candidate.min_duty = parse_percent(value, cpu_candidate.min_duty);
        else if (strcmp(key, "cpu.max") == 0) cpu_candidate.max_duty = parse_percent(value, cpu_candidate.max_duty);
        else if (strcmp(key, "case.min") == 0) case_candidate.min_duty = parse_percent(value, case_candidate.min_duty);
        else if (strcmp(key, "case.max") == 0) case_candidate.max_duty = parse_percent(value, case_candidate.max_duty);
        else if (strcmp(key, "usb_timeout") == 0) usb_timeout_candidate = parse_u32_default(value, usb_timeout_candidate);
        else if (strcmp(key, "ramp") == 0) ramp_candidate = parse_percent(value, ramp_candidate);
        else if (strcmp(key, "boot") == 0) boot_candidate = parse_percent(value, boot_candidate);
        else if (strcmp(key, "timeout") == 0) timeout_candidate = parse_percent(value, timeout_candidate);
        else if (strcmp(key, "sensor_failure") == 0) sensor_failure_candidate = parse_percent(value, sensor_failure_candidate);
        else if (strcmp(key, "overtemp") == 0) overtemp_candidate = parse_percent(value, overtemp_candidate);
    }

    if (!validate_fan(cpu_candidate) || !validate_fan(case_candidate) ||
        usb_timeout_candidate < 1000 || usb_timeout_candidate > 30000 ||
        boot_candidate < 40 || timeout_candidate < 50 || sensor_failure_candidate < 50 || overtemp_candidate != 100) {
        return reject_config(34);
    }

    g_cpu_config = cpu_candidate;
    g_case_config = case_candidate;
    g_usb_timeout_ms = usb_timeout_candidate;
    g_boot_duty = boot_candidate;
    g_timeout_duty = timeout_candidate;
    g_sensor_failure_duty = sensor_failure_candidate;
    g_overtemp_duty = overtemp_candidate;
    g_max_pwm_step_percent_per_second = ramp_candidate;
    snprintf(g_config_id, sizeof(g_config_id), "%s", config_id);
    g_last_error = 0;
    return true;
}

void fan_control_update_telemetry(const ProtocolPacket& packet, uint32_t now_ms) {
    g_telemetry.has_cpu = packet.has_cpu;
    g_telemetry.has_gpu = packet.has_gpu;
    g_telemetry.has_motherboard = packet.has_motherboard;
    g_telemetry.has_ram = packet.has_ram;
    g_telemetry.cpu = packet.cpu;
    g_telemetry.gpu = packet.gpu;
    g_telemetry.motherboard = packet.motherboard;
    g_telemetry.ram = packet.ram;
    g_have_telemetry = true;
    g_last_rx_ms = now_ms;
}

void fan_control_tick(uint32_t now_ms) {
    uint32_t elapsed = g_last_tick_ms == 0 ? CONTROL_TICK_MS : now_ms - g_last_tick_ms;
    g_last_tick_ms = now_ms;

    if (!g_have_telemetry) {
        g_state = FanControlState::BootFallback;
        g_cpu_duty = g_boot_duty;
        g_case_duty = g_boot_duty;
        pwm_outputs_set(g_cpu_duty, g_case_duty);
        return;
    }

    if (now_ms - g_last_rx_ms > g_usb_timeout_ms) {
        g_state = FanControlState::UsbTimeoutFallback;
        g_cpu_duty = g_timeout_duty;
        g_case_duty = g_timeout_duty;
        pwm_outputs_set(g_cpu_duty, g_case_duty);
        return;
    }

    if (overtemp()) {
        g_state = FanControlState::OverTempFallback;
        g_cpu_duty = g_overtemp_duty;
        g_case_duty = g_overtemp_duty;
        pwm_outputs_set(g_cpu_duty, g_case_duty);
        return;
    }

    float cpu_source = 0;
    float case_source = 0;
    if (!source_value(g_cpu_config, &cpu_source) || !source_value(g_case_config, &case_source)) {
        g_state = FanControlState::SensorFailureFallback;
        g_cpu_duty = g_sensor_failure_duty;
        g_case_duty = g_sensor_failure_duty;
        pwm_outputs_set(g_cpu_duty, g_case_duty);
        return;
    }

    uint8_t target_cpu = clamp_duty(evaluate_curve(g_cpu_config, cpu_source), g_cpu_config);
    uint8_t target_case = clamp_duty(evaluate_curve(g_case_config, case_source), g_case_config);
    target_cpu = apply_hysteresis(target_cpu, cpu_source, &g_last_cpu_source, &g_have_cpu_source, g_cpu_duty, g_cpu_config.hysteresis_c);
    target_case = apply_hysteresis(target_case, case_source, &g_last_case_source, &g_have_case_source, g_case_duty, g_case_config.hysteresis_c);

    g_cpu_duty = apply_ramp(g_cpu_duty, target_cpu, elapsed);
    g_case_duty = apply_ramp(g_case_duty, target_case, elapsed);
    g_state = FanControlState::Normal;
    pwm_outputs_set(g_cpu_duty, g_case_duty);
}

FanControlState fan_control_state() {
    return g_state;
}

const char* fan_control_state_name() {
    switch (g_state) {
        case FanControlState::BootFallback: return "boot";
        case FanControlState::Normal: return "normal";
        case FanControlState::UsbTimeoutFallback: return "timeout";
        case FanControlState::SensorFailureFallback: return "sensor_failure";
        case FanControlState::OverTempFallback: return "overtemp";
        case FanControlState::ConfigRejected: return "config_rejected";
    }
    return "unknown";
}

const char* fan_control_config_id() {
    return g_config_id;
}

uint32_t fan_control_last_rx_ms() {
    return g_last_rx_ms;
}

int fan_control_last_error() {
    return g_last_error;
}
