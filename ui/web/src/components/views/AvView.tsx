import type { CapabilityId, DeviceDescriptor } from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { CapabilityRenderer } from '../capability/CapabilityRenderer';
import { ViewHeader } from './ViewHeader';

function capsOf(devices: DeviceDescriptor[], id: CapabilityId) {
  return devices.flatMap((device) => device.capabilities.filter((c) => c.id === id).map((capability) => ({ device, capability })));
}

/** Audio patch bay + true-coordinate topology + per-VCP DDC/CI matrices, all capability-driven. */
export function AvView() {
  const { snapshot } = useHub();
  const routing = capsOf(snapshot.devices, 'audioRouting');
  const topology = capsOf(snapshot.devices, 'displayTopology');
  const ddc = capsOf(snapshot.devices, 'displayDdc');

  return (
    <div className="flex flex-col gap-6">
      <ViewHeader
        engrave="CORE AUDIO · DISPLAYCONFIG · DDC/CI MCCS 2.1"
        title="音频与显示"
        desc="默认播放与通信设备一键切换；显示布局按真实桌面坐标排布，任何布局或 HDR 更改都需在 15 秒内确认，否则自动还原；DDC/CI 每个 VCP 独立校验权限与回读。"
      />
      <div className="grid grid-cols-1 gap-6 xl:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
        <div className="flex min-w-0 flex-col gap-6">
          {routing.map(({ device, capability }) => (
            <div key={device.id + capability.id} className="flex flex-col gap-2">
              <span className="text-[12.5px] text-[var(--ink-3)]">音频跳线盘 · PATCH BAY</span>
              <CapabilityRenderer device={device} capability={capability} />
            </div>
          ))}
        </div>
        <div className="flex min-w-0 flex-col gap-6">
          {topology.map(({ device, capability }) => (
            <div key={device.id + capability.id} className="flex flex-col gap-2">
              <span className="text-[12.5px] text-[var(--ink-3)]">显示拓扑画布 · TOPOLOGY</span>
              <CapabilityRenderer device={device} capability={capability} />
            </div>
          ))}
        </div>
      </div>
      {ddc.map(({ device, capability }) => (
        <div key={device.id + capability.id} className="flex flex-col gap-2">
          <span className="text-[12.5px] text-[var(--ink-3)]">{device.shortName} · 逐 VCP 权限矩阵 · DDC/CI MATRIX</span>
          <CapabilityRenderer device={device} capability={capability} />
        </div>
      ))}
    </div>
  );
}
