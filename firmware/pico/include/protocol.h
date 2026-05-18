#pragma once

#include <stddef.h>
#include <stdint.h>

#include "config.h"

enum class PacketKind {
    Unknown,
    Telemetry,
    Heartbeat,
    StatusRequest,
    Config
};

struct ProtocolPacket {
    PacketKind kind = PacketKind::Unknown;
    uint32_t seq = 0;
    uint32_t ms = 0;
    bool has_cpu = false;
    bool has_gpu = false;
    bool has_motherboard = false;
    bool has_ram = false;
    float cpu = 0;
    float gpu = 0;
    float motherboard = 0;
    float ram = 0;
    char config_id[40] = {0};
    uint16_t chunk_index = 0;
    uint16_t chunk_count = 0;
    char payload[MAX_CONFIG_PAYLOAD] = {0};
};

struct ProtocolResult {
    bool ok = false;
    int error_code = 0;
    const char* error = nullptr;
    ProtocolPacket packet;
};

ProtocolResult protocol_parse_line(const char* line);
bool protocol_accept_sequence(uint32_t seq);
void protocol_format_ack(char* out, size_t out_len, uint32_t seq, bool ok, int err);
void protocol_format_error(char* out, size_t out_len, uint32_t seq, int err, const char* msg);
void protocol_format_status(
    char* out,
    size_t out_len,
    uint32_t seq,
    const char* state,
    uint8_t cpu_duty,
    uint8_t case_duty,
    uint32_t last_rx_ms,
    const char* config_id,
    int err);
