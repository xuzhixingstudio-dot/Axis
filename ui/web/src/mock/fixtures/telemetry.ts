import type { DeviceDescriptor, TelemetryState } from '@unihub/shared';

function clamp(v: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, v));
}

/**
 * Generates subtle, physically plausible thermal & electrical jitter for the
 * live oscilloscope sparklines in the development sandbox.
 */
export function tickDeviceTelemetry(devices: DeviceDescriptor[], competitiveMode: boolean): DeviceDescriptor[] {
  const jitterScale = competitiveMode ? 0.35 : 1;

  return devices.map((dev) => {
    if (dev.handleState === 'maintenance-locked' || dev.handleState === 'released') return dev;
    const hasTelemetry = dev.capabilities.some((c) => c.id === 'telemetry');
    if (!hasTelemetry) return dev;

    return {
      ...dev,
      capabilities: dev.capabilities.map((cap) => {
        if (cap.id !== 'telemetry') return cap;
        const state = cap.state as TelemetryState;
        const nextMetrics = state.metrics.map((m) => {
          const span = (m.max - m.min) * 0.012 * jitterScale;
          const delta = (Math.random() - 0.49) * span;
          const rawNext = clamp(m.value + delta, m.min + (m.max - m.min) * 0.08, m.max * 0.92);
          const nextValue = Number(rawNext.toFixed(m.decimals));
          const nextHistory = [...m.history.slice(-23), nextValue];
          return {
            ...m,
            value: nextValue,
            history: nextHistory
          };
        });

        return {
          ...cap,
          state: {
            ...state,
            pollIntervalMs: competitiveMode ? 2500 : 1100,
            metrics: nextMetrics
          }
        };
      })
    };
  });
}
