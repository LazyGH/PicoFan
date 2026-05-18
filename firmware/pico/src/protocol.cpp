#include "protocol.h"

#include <ctype.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "crc32.h"

static uint32_t g_recent_seq[32] = {0};
static uint8_t g_recent_index = 0;

static bool is_ascii(const char* text) {
    for (const unsigned char* p = reinterpret_cast<const unsigned char*>(text); *p; ++p) {
        if (*p > 0x7F) {
            return false;
        }
    }
    return true;
}

static bool parse_hex_u32(const char* text, uint32_t* value) {
    char* end = nullptr;
    unsigned long parsed = strtoul(text, &end, 16);
    if (end == text || *end != '\0') {
        return false;
    }
    *value = static_cast<uint32_t>(parsed);
    return true;
}

static bool token_matches(const char* start, size_t length, const char* key) {
    size_t key_len = strlen(key);
    return length > key_len + 1 && strncmp(start, key, key_len) == 0 && start[key_len] == '=';
}

static bool field_value(const char* fields, const char* key, char* out, size_t out_len) {
    const char* token = fields;
    while (token && *token) {
        while (*token == ' ') token++;
        const char* next = strchr(token, ' ');
        size_t length = next ? static_cast<size_t>(next - token) : strlen(token);
        if (token_matches(token, length, key)) {
            size_t key_len = strlen(key);
            size_t value_len = length - key_len - 1;
            if (value_len >= out_len) {
                return false;
            }
            memcpy(out, token + key_len + 1, value_len);
            out[value_len] = '\0';
            return true;
        }
        if (!next) break;
        token = next + 1;
    }
    return false;
}

static bool parse_float_optional(bool present, const char* text, bool* has_value, float* value) {
    if (!present || strcmp(text, "nan") == 0 || strcmp(text, "NaN") == 0) {
        *has_value = false;
        *value = 0;
        return true;
    }
    char* end = nullptr;
    float parsed = strtof(text, &end);
    if (end == text || *end != '\0' || parsed < -40.0f || parsed > 150.0f) {
        return false;
    }
    *has_value = true;
    *value = parsed;
    return true;
}

static bool parse_u32(bool present, const char* text, uint32_t* value) {
    if (!present) return false;
    char* end = nullptr;
    unsigned long parsed = strtoul(text, &end, 10);
    if (end == text || *end != '\0') {
        return false;
    }
    *value = static_cast<uint32_t>(parsed);
    return true;
}

static PacketKind parse_kind(bool present, const char* text) {
    if (!present) return PacketKind::Unknown;
    if (strcmp(text, "telemetry") == 0) return PacketKind::Telemetry;
    if (strcmp(text, "heartbeat") == 0) return PacketKind::Heartbeat;
    if (strcmp(text, "status_request") == 0) return PacketKind::StatusRequest;
    if (strcmp(text, "config") == 0) return PacketKind::Config;
    return PacketKind::Unknown;
}

ProtocolResult protocol_parse_line(const char* line) {
    ProtocolResult result;
    size_t len = strlen(line);
    if (len == 0 || len > MAX_LINE_LENGTH) {
        result.error_code = 1;
        result.error = "bad_length";
        return result;
    }
    if (!is_ascii(line)) {
        result.error_code = 2;
        result.error = "non_ascii";
        return result;
    }
    if (strncmp(line, "PC2PICO ", 8) != 0) {
        result.error_code = 3;
        result.error = "direction";
        return result;
    }

    const char* crc_field = strstr(line, " crc=");
    if (!crc_field) {
        result.error_code = 4;
        result.error = "missing_crc";
        return result;
    }

    uint32_t expected = 0;
    if (!parse_hex_u32(crc_field + 5, &expected)) {
        result.error_code = 5;
        result.error = "bad_crc_field";
        return result;
    }

    size_t prefix_len = static_cast<size_t>(crc_field - line);
    uint32_t actual = crc32_ascii(line, prefix_len);
    if (actual != expected) {
        result.error_code = 6;
        result.error = "crc_mismatch";
        return result;
    }

    char buffer[MAX_LINE_LENGTH + 1];
    memcpy(buffer, line, prefix_len);
    buffer[prefix_len] = '\0';

    const char* fields = buffer + 8;
    char value[128];
    if (!field_value(fields, "v", value, sizeof(value)) || strcmp(value, "1") != 0) {
        result.error_code = 7;
        result.error = "version";
        return result;
    }

    result.packet.kind = parse_kind(field_value(fields, "kind", value, sizeof(value)), value);
    if (result.packet.kind == PacketKind::Unknown) {
        result.error_code = 8;
        result.error = "kind";
        return result;
    }

    if (!parse_u32(field_value(fields, "seq", value, sizeof(value)), value, &result.packet.seq)) {
        result.error_code = 9;
        result.error = "seq";
        return result;
    }

    parse_u32(field_value(fields, "ms", value, sizeof(value)), value, &result.packet.ms);

    if (result.packet.kind == PacketKind::Telemetry) {
        if (!parse_float_optional(field_value(fields, "cpu", value, sizeof(value)), value, &result.packet.has_cpu, &result.packet.cpu)) {
            result.error_code = 10;
            result.error = "cpu";
            return result;
        }
        if (!parse_float_optional(field_value(fields, "gpu", value, sizeof(value)), value, &result.packet.has_gpu, &result.packet.gpu)) {
            result.error_code = 11;
            result.error = "gpu";
            return result;
        }
        if (!parse_float_optional(field_value(fields, "motherboard", value, sizeof(value)), value, &result.packet.has_motherboard, &result.packet.motherboard)) {
            result.error_code = 12;
            result.error = "motherboard";
            return result;
        }
        if (!parse_float_optional(field_value(fields, "ram", value, sizeof(value)), value, &result.packet.has_ram, &result.packet.ram)) {
            result.error_code = 13;
            result.error = "ram";
            return result;
        }
    }

    if (result.packet.kind == PacketKind::Config) {
        char config_id[40];
        char chunk[24];
        char payload[MAX_CONFIG_PAYLOAD];
        if (!field_value(fields, "configId", config_id, sizeof(config_id)) ||
            !field_value(fields, "chunk", chunk, sizeof(chunk)) ||
            !field_value(fields, "payload", payload, sizeof(payload))) {
            result.error_code = 14;
            result.error = "config_fields";
            return result;
        }
        snprintf(result.packet.config_id, sizeof(result.packet.config_id), "%s", config_id);
        if (sscanf(chunk, "%hu/%hu", &result.packet.chunk_index, &result.packet.chunk_count) != 2 ||
            result.packet.chunk_index < 1 ||
            result.packet.chunk_count < 1 ||
            result.packet.chunk_index > result.packet.chunk_count) {
            result.error_code = 15;
            result.error = "chunk";
            return result;
        }
        snprintf(result.packet.payload, sizeof(result.packet.payload), "%s", payload);
    }

    result.ok = true;
    return result;
}

bool protocol_accept_sequence(uint32_t seq) {
    for (uint32_t seen : g_recent_seq) {
        if (seen == seq) {
            return false;
        }
    }
    g_recent_seq[g_recent_index++ % 32] = seq;
    return true;
}

static void add_crc(char* out, size_t out_len, const char* prefix) {
    uint32_t crc = crc32_ascii(prefix, strlen(prefix));
    snprintf(out, out_len, "%s crc=%08lX", prefix, static_cast<unsigned long>(crc));
}

void protocol_format_ack(char* out, size_t out_len, uint32_t seq, bool ok, int err) {
    char prefix[160];
    snprintf(prefix, sizeof(prefix), "PICO2PC v=1 kind=ack seq=%lu ok=%d err=%d",
             static_cast<unsigned long>(seq), ok ? 1 : 0, err);
    add_crc(out, out_len, prefix);
}

void protocol_format_error(char* out, size_t out_len, uint32_t seq, int err, const char* msg) {
    char prefix[192];
    snprintf(prefix, sizeof(prefix), "PICO2PC v=1 kind=error seq=%lu err=%d msg=%s",
             static_cast<unsigned long>(seq), err, msg ? msg : "error");
    add_crc(out, out_len, prefix);
}

void protocol_format_status(
    char* out,
    size_t out_len,
    uint32_t seq,
    const char* state,
    uint8_t cpu_duty,
    uint8_t case_duty,
    uint32_t last_rx_ms,
    const char* config_id,
    int err) {
    char prefix[256];
    snprintf(prefix, sizeof(prefix),
             "PICO2PC v=1 kind=status seq=%lu state=%s cpuDuty=%u caseDuty=%u lastRxMs=%lu configId=%s err=%d",
             static_cast<unsigned long>(seq),
             state ? state : "unknown",
             cpu_duty,
             case_duty,
             static_cast<unsigned long>(last_rx_ms),
             config_id ? config_id : "compiled-default",
             err);
    add_crc(out, out_len, prefix);
}
