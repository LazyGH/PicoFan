# Wiring

Target board: Waveshare RP2040-Zero.

Default firmware pin mapping:

| Function | GPIO | Notes |
|---|---:|---|
| CPU fan PWM | GP29 | 25 kHz hardware PWM output |
| Case fan PWM | GP28 | 25 kHz hardware PWM output |
| Onboard WS2812 LED | GP16 | Status LED, do not use for fans |
| USB CDC serial | USB-C | Telemetry/config/status |
| GND | GND | Must share ground with PC/fan power |

Per fan:

```text
Fan 12 V power -> motherboard/PSU fan power
Fan ground     -> shared PC/Pico ground
Fan PWM input  -> Pico GPIO PWM output
Fan tach/RPM   -> optional or disconnected
```

Do not connect fan 12 V to Pico GPIO, 3V3, VSYS, or VBUS. Direct GPIO PWM is accepted for this MVP only because no transistor/open-drain stage is available; bench-test your exact fan before installing it in the PC case.

Bench-test at 25%, 50%, 75%, and 100% duty. Also test Pico reboot fallback and USB timeout fallback before relying on the controller.
