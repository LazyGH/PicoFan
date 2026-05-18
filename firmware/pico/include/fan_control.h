#pragma once

#include <stdint.h>

#include "protocol.h"

enum class FanControlState {
    BootFallback,
    Normal,
    UsbTimeoutFallback,
    SensorFailureFallback,
    OverTempFallback,
    ConfigRejected
};

struct FanTelemetry {
    bool has_cpu = false;
    bool has_gpu = false;
    bool has_motherboard = false;
    bool has_ram = false;
    float cpu = 0;
    float gpu = 0;
    float motherboard = 0;
    float ram = 0;
};

void fan_control_init();
void fan_control_load_config_id(const char* config_id);
bool fan_control_apply_config_payload(const char* config_id, const char* payload);
void fan_control_update_telemetry(const ProtocolPacket& packet, uint32_t now_ms);
void fan_control_tick(uint32_t now_ms);
FanControlState fan_control_state();
const char* fan_control_state_name();
const char* fan_control_config_id();
uint32_t fan_control_last_rx_ms();
int fan_control_last_error();
