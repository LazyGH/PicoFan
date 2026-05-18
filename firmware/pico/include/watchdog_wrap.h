#pragma once

#include <stdint.h>

void watchdog_wrap_init(uint32_t timeout_ms);
void watchdog_wrap_feed();
bool watchdog_wrap_caused_reboot();
