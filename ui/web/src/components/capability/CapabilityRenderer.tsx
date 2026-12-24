import {
  isCapabilityWritable,
  type AncState, type AudioBalanceState, type AudioRoutingState, type BatteryState,
  type CapabilityDescriptor, type CapabilityId, type DeviceDescriptor, type DisplayDdcState,
  type DisplayTopologyState, type DpiState, type EqState, type FanCurveState,
  type GamepadTuningState, type MouseSensorState, type PollingRateState,
  type PowerManagementState, type RgbState, type TelemetryState
} from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { HANDLE_LABEL } from '../hub/deviceText';
import { CapabilityCard } from './CapabilityCard';
import { BatteryModule } from './BatteryModule';
import { DpiStageModule } from './DpiStageModule';
import { PollingRateModule } from './PollingRateModule';
import { SensorTuningModule } from './SensorTuningModule';
import { PowerMgmtModule } from './PowerMgmtModule';
import { AncControlModule } from './AncControlModule';
import { AudioBalanceModule } from './AudioBalanceModule';
import { EqCurveModule } from './EqCurveModule';
import { DisplayDdcModule } from './DisplayDdcModule';
import { TelemetryModule } from './TelemetryModule';
import { ThermalCurveModule } from './ThermalCurveModule';
import { AudioRoutingModule } from './AudioRoutingModule';
import { DisplayTopologyModule } from './DisplayTopologyModule';
import { GamepadTuningModule } from './GamepadTuningModule';
import { RgbBridgeModule } from './RgbBridgeModule';

export const WIDE = new Set<CapabilityId>([
  'eq', 'displayDdc', 'telemetry', 'fanCurve', 'audioRouting', 'displayTopology', 'gamepadTuning', 'dpi'
]);

interface CapabilityRendererProps {
  device: DeviceDescriptor;
  capability: CapabilityDescriptor;
  /** Render the module body only (no card chrome) for composed views. */
  bare?: boolean;
  /** Layout override so a lone narrow card can close a grid hole. */
  span?: 1 | 2;
}

/**
 * Strictly capability-driven: dispatches on CapabilityId and descriptor state only.
 * Zero brand checks, zero brand pages.
 */
export function CapabilityRenderer({ device, capability, bare, span }: CapabilityRendererProps) {
  const { mutate, simulateReadback } = useHub();
  const writable = isCapabilityWritable(capability, device.handleState);
  const patch = (p: Record<string, unknown>, silent = false) => void mutate(device.id, capability.id, p, silent);
  const s = capability.state;

  const body = (() => {
    switch (capability.id) {
      case 'battery': return <BatteryModule state={s as BatteryState} />;
      case 'dpi': return <DpiStageModule state={s as DpiState} writable={writable} onPatch={patch} />;
      case 'pollingRate': return <PollingRateModule state={s as PollingRateState} writable={writable} onPatch={patch} />;
      case 'mouseSensor': return <SensorTuningModule state={s as MouseSensorState} writable={writable} onPatch={patch} />;
      case 'powerManagement': return <PowerMgmtModule state={s as PowerManagementState} writable={writable} onPatch={patch} />;
      case 'anc': return <AncControlModule state={s as AncState} writable={writable} onPatch={patch} />;
      case 'audioBalance': return <AudioBalanceModule state={s as AudioBalanceState} writable={writable} onPatch={patch} />;
      case 'eq': return <EqCurveModule state={s as EqState} writable={writable} onPatch={patch} />;
      case 'displayDdc':
        return (
          <DisplayDdcModule
            state={s as DisplayDdcState}
            writable={writable}
            onPatch={patch}
            onSimulateReadbackFail={(code) => simulateReadback(device.id, 'displayDdc', code)}
          />
        );
      case 'telemetry': return <TelemetryModule state={s as TelemetryState} />;
      case 'fanCurve': return <ThermalCurveModule state={s as FanCurveState} />;
      case 'audioRouting': return <AudioRoutingModule state={s as AudioRoutingState} writable={writable} onPatch={patch} />;
      case 'displayTopology':
        return (
          <DisplayTopologyModule
            state={s as DisplayTopologyState}
            writable={writable}
            onPatch={patch}
          />
        );
      case 'gamepadTuning': return <GamepadTuningModule state={s as GamepadTuningState} writable={writable} onPatch={patch} />;
      case 'rgb': return <RgbBridgeModule state={s as RgbState} />;
      default:
        return <p className="text-[12px] text-[var(--ink-3)]">能力契约已绑定，等待模块 · {capability.id}</p>;
    }
  })();

  if (bare) return body;
  return (
    <CapabilityCard capability={capability} writable={writable} handleLock={device.handleState === 'acquired' ? undefined : HANDLE_LABEL[device.handleState]} span={span ?? (WIDE.has(capability.id) ? 2 : 1)}>
      {body}
    </CapabilityCard>
  );
}
