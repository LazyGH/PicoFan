#pragma once

#include <stdint.h>

#include "config.h"

struct StoredConfig {
    bool valid = false;
    uint32_t generation = 0;
    char config_id[40] = {0};
    char payload[MAX_CONFIG_PAYLOAD + 1] = {0};
    uint16_t payload_len = 0;
};

StoredConfig storage_load();
bool storage_save_if_changed(const char* config_id, const char* payload);
