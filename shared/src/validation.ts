import type { CapabilityDescriptor, DisplayDdcState } from './capabilities';
import type { DeviceDescriptor, HandleState } from './device';

// A failed readback revokes write permission immediately.
export function downgradeCapabilityOnReadbackFailure<T extends CapabilityDescriptor>(
  cap: T,
  reason: string
): T {
  return {
    ...cap,
    access: 'read',
    health: 'degraded',
    reason,
    lastSyncedAt: new Date().toISOString()
  };
}

export function isCapabilityWritable(
  cap: CapabilityDescriptor,
  handleState: HandleState,
  // Legacy callers pass global maintenance activity. Only the device handle is authoritative.
  _maintenanceActive?: boolean
): boolean {
  if (handleState !== 'acquired') return false;
  return cap.access === 'write' && cap.health === 'healthy';
}

export function formatAccessLabel(cap: CapabilityDescriptor): string {
  if (cap.health === 'degraded') return 'DEGRADED · READ LOCK';
  if (isCapabilityDegraded(cap)) return '部分只读 · VCP DEGRADED';
  if (cap.access === 'write') return 'VERIFIED WRITE';
  if (cap.access === 'locked') return 'TIER 2 LOCKED';
  return 'READ-ONLY';
}

export function isCapabilityDegraded(cap: CapabilityDescriptor): boolean {
  return cap.health === 'degraded' ||
    (cap.id === 'displayDdc' && (cap.state as DisplayDdcState).hasDegradedControls);
}

export function maintenanceVendors(devices: DeviceDescriptor[]) {
  const vendors = new Map<string, string>();
  for (const d of devices) {
    if (d.category !== 'session') vendors.set(d.vendorKey, d.vendorLabel);
  }
  return Array.from(vendors, ([key, label]) => ({ key, label }));
}
