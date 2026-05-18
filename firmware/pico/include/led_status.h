#pragma once

#include <stdint.h>

#include "fan_control.h"

enum class LedState {
    Off,
    BootWaitingTelemetry,
    Normal,
    ConfigApplying,
    ConfigRejected,
    UsbTimeoutFallback,
    SensorFailureFallback,
    OverTempFallback,
    WatchdogRecovered
};

void status_led_init();
void status_led_task(uint32_t now_ms, LedState state);
LedState led_state_from_fan_state(FanControlState state, bool watchdog_recovered);
