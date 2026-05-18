#include "pwm_outputs.h"

#include "config.h"
#include "hardware/clocks.h"
#include "hardware/gpio.h"
#include "hardware/pwm.h"

static constexpr uint16_t kWrap = 999;
static uint8_t g_cpu_duty = BOOT_DUTY_PERCENT;
static uint8_t g_case_duty = BOOT_DUTY_PERCENT;

static void configure_pin(uint gpio) {
    gpio_set_function(gpio, GPIO_FUNC_PWM);
    uint slice = pwm_gpio_to_slice_num(gpio);
    pwm_config cfg = pwm_get_default_config();
    float divider = static_cast<float>(clock_get_hz(clk_sys)) / static_cast<float>(PWM_FREQ_HZ * (kWrap + 1));
    pwm_config_set_clkdiv(&cfg, divider);
    pwm_config_set_wrap(&cfg, kWrap);
    pwm_init(slice, &cfg, true);
}

static void set_pin_duty(uint gpio, uint8_t duty) {
    duty = duty > 100 ? 100 : duty;
    uint16_t level = static_cast<uint16_t>((static_cast<uint32_t>(kWrap + 1) * duty) / 100u);
    pwm_set_gpio_level(gpio, level);
}

void pwm_outputs_init() {
    configure_pin(CPU_FAN_PWM_GPIO);
    configure_pin(CASE_FAN_PWM_GPIO);
    pwm_outputs_set_all(BOOT_DUTY_PERCENT);
}

void pwm_outputs_set(uint8_t cpu_duty_percent, uint8_t case_duty_percent) {
    g_cpu_duty = cpu_duty_percent > 100 ? 100 : cpu_duty_percent;
    g_case_duty = case_duty_percent > 100 ? 100 : case_duty_percent;
    set_pin_duty(CPU_FAN_PWM_GPIO, g_cpu_duty);
    set_pin_duty(CASE_FAN_PWM_GPIO, g_case_duty);
}

void pwm_outputs_set_all(uint8_t duty_percent) {
    pwm_outputs_set(duty_percent, duty_percent);
}

uint8_t pwm_outputs_cpu_duty() {
    return g_cpu_duty;
}

uint8_t pwm_outputs_case_duty() {
    return g_case_duty;
}
