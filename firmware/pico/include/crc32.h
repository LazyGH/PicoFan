#pragma once

#include <stddef.h>
#include <stdint.h>

uint32_t crc32_compute(const uint8_t* data, size_t length);
uint32_t crc32_ascii(const char* text, size_t length);
