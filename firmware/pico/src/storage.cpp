#include "storage.h"

#include <stddef.h>
#include <stdio.h>
#include <string.h>

#include "crc32.h"
#include "hardware/flash.h"
#include "hardware/sync.h"
#include "pico/stdlib.h"

#ifndef PICO_FLASH_SIZE_BYTES
#define PICO_FLASH_SIZE_BYTES (2 * 1024 * 1024)
#endif

static constexpr uint32_t kMagic = 0x50464346u; // PFCF
static constexpr uint16_t kVersion = 1;
static constexpr uint32_t kSlotSize = FLASH_SECTOR_SIZE;
static constexpr uint32_t kSlotAOffset = PICO_FLASH_SIZE_BYTES - (2u * kSlotSize);
static constexpr uint32_t kSlotBOffset = PICO_FLASH_SIZE_BYTES - kSlotSize;

struct FlashSlot {
    uint32_t magic;
    uint16_t version;
    uint16_t payload_len;
    uint32_t generation;
    char config_id[40];
    char payload[MAX_CONFIG_PAYLOAD + 1];
    uint32_t crc;
};

static const FlashSlot* slot_at(uint32_t offset) {
    return reinterpret_cast<const FlashSlot*>(XIP_BASE + offset);
}

static uint32_t slot_crc(const FlashSlot& slot) {
    return crc32_compute(reinterpret_cast<const uint8_t*>(&slot), offsetof(FlashSlot, crc));
}

static StoredConfig read_slot(uint32_t offset) {
    const FlashSlot& slot = *slot_at(offset);
    StoredConfig result;
    if (slot.magic != kMagic ||
        slot.version != kVersion ||
        slot.payload_len > MAX_CONFIG_PAYLOAD ||
        slot.crc != slot_crc(slot)) {
        return result;
    }

    result.valid = true;
    result.generation = slot.generation;
    result.payload_len = slot.payload_len;
    memcpy(result.config_id, slot.config_id, sizeof(result.config_id));
    memcpy(result.payload, slot.payload, result.payload_len);
    result.payload[result.payload_len] = '\0';
    return result;
}

StoredConfig storage_load() {
    StoredConfig a = read_slot(kSlotAOffset);
    StoredConfig b = read_slot(kSlotBOffset);
    if (a.valid && b.valid) {
        return a.generation >= b.generation ? a : b;
    }
    if (a.valid) return a;
    if (b.valid) return b;
    return {};
}

bool storage_save_if_changed(const char* config_id, const char* payload) {
    if (!config_id || !payload) {
        return false;
    }
    size_t payload_len = strlen(payload);
    if (payload_len == 0 || payload_len > MAX_CONFIG_PAYLOAD) {
        return false;
    }

    StoredConfig current = storage_load();
    if (current.valid &&
        strcmp(current.config_id, config_id) == 0 &&
        current.payload_len == payload_len &&
        memcmp(current.payload, payload, payload_len) == 0) {
        return true;
    }

    FlashSlot slot{};
    slot.magic = kMagic;
    slot.version = kVersion;
    slot.payload_len = static_cast<uint16_t>(payload_len);
    slot.generation = current.valid ? current.generation + 1u : 1u;
    snprintf(slot.config_id, sizeof(slot.config_id), "%s", config_id);
    memcpy(slot.payload, payload, payload_len);
    slot.crc = slot_crc(slot);

    uint8_t page_buffer[FLASH_SECTOR_SIZE];
    memset(page_buffer, 0xFF, sizeof(page_buffer));
    memcpy(page_buffer, &slot, sizeof(slot));

    uint32_t target = current.valid && (current.generation % 2u == 1u) ? kSlotBOffset : kSlotAOffset;
    uint32_t ints = save_and_disable_interrupts();
    flash_range_erase(target, FLASH_SECTOR_SIZE);
    flash_range_program(target, page_buffer, FLASH_SECTOR_SIZE);
    restore_interrupts(ints);

    StoredConfig after = read_slot(target);
    return after.valid && strcmp(after.config_id, config_id) == 0;
}
