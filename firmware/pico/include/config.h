#pragma once

#include <stdint.h>

// Waveshare RP2040-Zero accepted MVP pin assignment.
// Adjust these before wiring if your board layout requires different GPIOs.
#define CPU_FAN_PWM_GPIO 29
#define CASE_FAN_PWM_GPIO 28
#define STATUS_LED_GPIO 16

#define PWM_FREQ_HZ 25000
#define BOOT_DUTY_PERCENT 70
#define USB_TIMEOUT_DUTY_PERCENT 80
#define SENSOR_FAILURE_DUTY_PERCENT 85
#define OVERTEMP_DUTY_PERCENT 100

#define PROTOCOL_VERSION 1
#define FIRMWARE_VERSION "0.1.0"
#define MAX_LINE_LENGTH 512
#define MAX_CONFIG_PAYLOAD 1024

#define USB_TIMEOUT_MS 5000
#define STATUS_REPORT_MS 1000
#define CONTROL_TICK_MS 100
#define MAX_PWM_STEP_PERCENT_PER_SECOND 10

#define CPU_OVERTEMP_C 90.0
#define GPU_OVERTEMP_C 85.0
#define MOTHERBOARD_OVERTEMP_C 75.0

// Fan power must stay on the PC fan header/PSU side. Never connect fan 12 V to Pico.
