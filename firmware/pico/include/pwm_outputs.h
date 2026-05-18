#pragma once

#include <stdint.h>

void pwm_outputs_init();
void pwm_outputs_set(uint8_t cpu_duty_percent, uint8_t case_duty_percent);
void pwm_outputs_set_all(uint8_t duty_percent);
uint8_t pwm_outputs_cpu_duty();
uint8_t pwm_outputs_case_duty();
