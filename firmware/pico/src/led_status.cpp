#include "led_status.h"

#include "config.h"
#include "hardware/pio.h"
#include "pico/stdlib.h"
#include "ws2812.pio.h"

static bool g_led_ready = false;
static uint32_t g_last_update_ms = 0;
static uint32_t g_last_pixel = 0xFFFFFFFFu;

static uint32_t grb(uint8_t r, uint8_t g, uint8_t b) {
    return (static_cast<uint32_t>(g) << 16u) | (static_cast<uint32_t>(r) << 8u) | b;
}

static bool blink(uint32_t now_ms, uint32_t period_ms) {
    return (now_ms % period_ms) < (period_ms / 2u);
}

static bool double_flash(uint32_t now_ms) {
    uint32_t t = now_ms % 2000u;
    return t < 120u || (t >= 240u && t < 360u);
}

static bool triple_flash(uint32_t now_ms) {
    uint32_t t = now_ms % 2000u;
    return t < 100u || (t >= 200u && t < 300u) || (t >= 400u && t < 500u);
}

static uint32_t pixel_for(uint32_t now_ms, LedState state) {
    switch (state) {
        case LedState::Off:
            return grb(0, 0, 0);
        case LedState::BootWaitingTelemetry:
            return blink(now_ms, 1000) ? grb(0, 0, 16) : grb(0, 0, 0);
        case LedState::Normal:
            return grb(0, 16, 0);
        case LedState::ConfigApplying: {
            uint8_t v = static_cast<uint8_t>(4 + ((now_ms / 80u) % 12u));
            return grb(0, v, v);
        }
        case LedState::ConfigRejected:
            return double_flash(now_ms) ? grb(24, 16, 0) : grb(0, 0, 0);
        case LedState::UsbTimeoutFallback:
            return blink(now_ms, 250) ? grb(24, 8, 0) : grb(0, 0, 0);
        case LedState::SensorFailureFallback:
            return blink(now_ms, 500) ? grb(16, 0, 16) : grb(0, 0, 0);
        case LedState::OverTempFallback:
            return blink(now_ms, 125) ? grb(32, 0, 0) : grb(0, 0, 0);
        case LedState::WatchdogRecovered:
            return triple_flash(now_ms) ? grb(24, 0, 12) : grb(0, 0, 0);
    }
    return grb(0, 0, 0);
}

void status_led_init() {
    PIO pio = pio0;
    uint sm = 0;
    uint offset = pio_add_program(pio, &ws2812_program);
    ws2812_program_init(pio, sm, offset, STATUS_LED_GPIO, 800000, false);
    g_led_ready = true;
}

void status_led_task(uint32_t now_ms, LedState state) {
    if (!g_led_ready || now_ms - g_last_update_ms < 50u) {
        return;
    }

    uint32_t pixel = pixel_for(now_ms, state);
    if (pixel != g_last_pixel) {
        pio_sm_put(pio0, 0, pixel << 8u);
        g_last_pixel = pixel;
    }
    g_last_update_ms = now_ms;
}

LedState led_state_from_fan_state(FanControlState state, bool watchdog_recovered) {
    if (watchdog_recovered && state == FanControlState::BootFallback) {
        return LedState::WatchdogRecovered;
    }
    switch (state) {
        case FanControlState::BootFallback:
            return LedState::BootWaitingTelemetry;
        case FanControlState::Normal:
            return LedState::Normal;
        case FanControlState::UsbTimeoutFallback:
            return LedState::UsbTimeoutFallback;
        case FanControlState::SensorFailureFallback:
            return LedState::SensorFailureFallback;
        case FanControlState::OverTempFallback:
            return LedState::OverTempFallback;
        case FanControlState::ConfigRejected:
            return LedState::ConfigRejected;
    }
    return LedState::Off;
}
