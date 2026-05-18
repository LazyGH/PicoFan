#include <stdio.h>
#include <string.h>

#include "config.h"
#include "fan_control.h"
#include "led_status.h"
#include "pico/stdlib.h"
#include "protocol.h"
#include "pwm_outputs.h"
#include "storage.h"
#include "watchdog_wrap.h"

static char g_line[MAX_LINE_LENGTH + 1];
static uint16_t g_line_len = 0;
static uint32_t g_status_seq = 1;
static uint32_t g_last_status_ms = 0;
static char g_config_id[40] = {0};
static char g_config_payload[MAX_CONFIG_PAYLOAD + 1] = {0};
static uint16_t g_config_expected_count = 0;
static uint16_t g_config_next_index = 1;
static size_t g_config_payload_len = 0;

static void send_line(const char* line) {
    puts(line);
}

static void send_status(uint32_t now_ms) {
    char out[320];
    protocol_format_status(
        out,
        sizeof(out),
        g_status_seq++,
        fan_control_state_name(),
        pwm_outputs_cpu_duty(),
        pwm_outputs_case_duty(),
        fan_control_last_rx_ms(),
        fan_control_config_id(),
        fan_control_last_error());
    send_line(out);
    g_last_status_ms = now_ms;
}

static void handle_packet(const ProtocolPacket& packet, uint32_t now_ms) {
    char out[240];

    if (!protocol_accept_sequence(packet.seq)) {
        protocol_format_error(out, sizeof(out), packet.seq, 20, "duplicate_seq");
        send_line(out);
        return;
    }

    switch (packet.kind) {
        case PacketKind::Telemetry:
            fan_control_update_telemetry(packet, now_ms);
            protocol_format_ack(out, sizeof(out), packet.seq, true, 0);
            send_line(out);
            break;
        case PacketKind::Heartbeat:
            protocol_format_ack(out, sizeof(out), packet.seq, true, 0);
            send_line(out);
            break;
        case PacketKind::StatusRequest:
            send_status(now_ms);
            break;
        case PacketKind::Config:
            if (packet.chunk_index == 1) {
                snprintf(g_config_id, sizeof(g_config_id), "%s", packet.config_id);
                g_config_expected_count = packet.chunk_count;
                g_config_next_index = 1;
                g_config_payload_len = 0;
                g_config_payload[0] = '\0';
            }

            if (g_config_expected_count == 0 ||
                packet.chunk_count != g_config_expected_count ||
                packet.chunk_index != g_config_next_index ||
                strcmp(packet.config_id, g_config_id) != 0) {
                protocol_format_ack(out, sizeof(out), packet.seq, false, 35);
                send_line(out);
                break;
            }

            {
                size_t chunk_len = strlen(packet.payload);
                if (g_config_payload_len + chunk_len >= sizeof(g_config_payload)) {
                    g_config_expected_count = 0;
                    protocol_format_ack(out, sizeof(out), packet.seq, false, 36);
                    send_line(out);
                    break;
                }

                memcpy(g_config_payload + g_config_payload_len, packet.payload, chunk_len);
                g_config_payload_len += chunk_len;
                g_config_payload[g_config_payload_len] = '\0';
                g_config_next_index++;
            }

            if (packet.chunk_index < packet.chunk_count) {
                protocol_format_ack(out, sizeof(out), packet.seq, true, 0);
                send_line(out);
                break;
            }

            if (fan_control_apply_config_payload(g_config_id, g_config_payload) &&
                storage_save_if_changed(g_config_id, g_config_payload)) {
                protocol_format_ack(out, sizeof(out), packet.seq, true, 0);
            } else {
                protocol_format_ack(out, sizeof(out), packet.seq, false, fan_control_last_error() ? fan_control_last_error() : 31);
            }
            g_config_expected_count = 0;
            send_line(out);
            break;
        case PacketKind::Unknown:
            protocol_format_error(out, sizeof(out), packet.seq, 21, "unknown_kind");
            send_line(out);
            break;
    }
}

static void handle_line(const char* line, uint32_t now_ms) {
    ProtocolResult result = protocol_parse_line(line);
    if (result.ok) {
        handle_packet(result.packet, now_ms);
        return;
    }

    char out[240];
    protocol_format_error(out, sizeof(out), result.packet.seq, result.error_code, result.error ? result.error : "parse_error");
    send_line(out);
}

static void poll_usb(uint32_t now_ms) {
    int ch;
    while ((ch = getchar_timeout_us(0)) != PICO_ERROR_TIMEOUT) {
        if (ch == '\r') {
            continue;
        }
        if (ch == '\n') {
            g_line[g_line_len] = '\0';
            if (g_line_len > 0) {
                handle_line(g_line, now_ms);
            }
            g_line_len = 0;
            continue;
        }
        if (g_line_len < MAX_LINE_LENGTH) {
            g_line[g_line_len++] = static_cast<char>(ch);
        } else {
            g_line_len = 0;
            char out[160];
            protocol_format_error(out, sizeof(out), 0, 1, "line_too_long");
            send_line(out);
        }
    }
}

int main() {
    pwm_outputs_init();
    fan_control_init();

    stdio_init_all();
    status_led_init();

    StoredConfig stored = storage_load();
    if (stored.valid) {
        fan_control_load_config_id(stored.config_id);
        fan_control_apply_config_payload(stored.config_id, stored.payload);
    }

    watchdog_wrap_init(2000);
    bool watchdog_recovered = watchdog_wrap_caused_reboot();

    uint32_t last_tick_ms = 0;
    while (true) {
        uint32_t now_ms = to_ms_since_boot(get_absolute_time());
        poll_usb(now_ms);

        if (now_ms - last_tick_ms >= CONTROL_TICK_MS) {
            fan_control_tick(now_ms);
            last_tick_ms = now_ms;
        }

        if (now_ms - g_last_status_ms >= STATUS_REPORT_MS) {
            send_status(now_ms);
        }

        status_led_task(now_ms, led_state_from_fan_state(fan_control_state(), watchdog_recovered));
        watchdog_wrap_feed();
        tight_loop_contents();
        sleep_ms(1);
    }
}
