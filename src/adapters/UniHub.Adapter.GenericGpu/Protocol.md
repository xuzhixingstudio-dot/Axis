# Generic GPU

Windows x64 D3DKMT read-only telemetry for PCI vendors 1002 and 8086.
The local key uses the boot-scoped adapter LUID and linked physical index.
NVIDIA remains exclusively with NVML. No control operations are registered.

[SDK field units](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmt_adapter_perfdata)
are tenths of °C, RPM and tenths of percent. Zero or missing fields and
values above 150 °C, 30000 RPM or 100% are omitted conservatively.
Fixtures are synthetic. No hardware verification is claimed.
