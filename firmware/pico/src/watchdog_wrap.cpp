#include "watchdog_wrap.h"

#include "hardware/watchdog.h"

static bool g_caused_reboot = false;

void watchdog_wrap_init(uint32_t timeout_ms) {
    g_caused_reboot = watchdog_caused_reboot();
    watchdog_enable(timeout_ms, 1);
}

void watchdog_wrap_feed() {
    watchdog_update();
}

bool watchdog_wrap_caused_reboot() {
    return g_caused_reboot;
}
