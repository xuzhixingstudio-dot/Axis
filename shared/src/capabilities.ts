export type CapabilityId =
  | 'battery'
  | 'powerManagement'
  | 'dpi'
  | 'mouseSensor'
  | 'pollingRate'
  | 'onboardProfile'
  | 'onboardRemap'
  | 'rapidTrigger'
  | 'anc'
  | 'eq'
  | 'audioBalance'
  | 'audioRouting'
  | 'adaptiveTrigger'
  | 'gamepadTuning'
  | 'telemetry'
  | 'fanCurve'
  | 'gpuPowerLimit'
  | 'rgb'
  | 'lcdScreen'
  | 'displayDdc'
  | 'displayTopology'
  | 'displayNetworkControl'
  | 'macroDeck';

export type CapabilityAccess = 'read' | 'write' | 'locked';

export type CapabilityHealth = 'healthy' | 'degraded' | 'offline';

export interface CapabilityDescriptor<TId extends CapabilityId = CapabilityId, TState = unknown> {
  id: TId;
  label: string;
  tier: 1 | 2 | 3;
  access: CapabilityAccess;
  health: CapabilityHealth;
  reason?: string;
  lastSyncedAt: string;
  syncSource: 'pull' | 'user-push' | 'scene-push';
  state: TState;
}

export interface BatteryState {
  percent: number;
  charging: boolean;
  wirelessState: 'active' | 'idle-sleep' | 'wired' | 'receiver-only';
  estimatedHoursLeft?: number;
  voltageMv?: number;
  connectionLabel: string;
}

export interface PowerManagementState {
  idleSleepMinutes: number;
  minMinutes: number;
  maxMinutes: number;
  lowBatteryThreshold: number;
  lowBatteryPollingDrop: boolean;
  lowBatteryTargetHz: number;
}

export interface DpiStage {
  index: number;
  value: number;
  color: string;
}

export interface DpiState {
  min: number;
  max: number;
  step: number;
  activeStageIndex: number;
  stages: DpiStage[];
  independentXY: boolean;
}

export interface MouseSensorState {
  lodMm: 1 | 2 | 3;
  motionSync: boolean;
  angleSnapping: boolean;
  asymmetricCutOff: boolean;
}

export interface PollingRateState {
  currentHz: number;
  supportedHz: number[];
  wirelessMaxHz: number;
  activeConnection: '2.4GHz' | 'wired' | 'bluetooth';
}

export interface OnboardProfileState {
  activeSlot: number;
  totalSlots: number;
  slotNames: string[];
}

export interface AncState {
  mode: 'off' | 'ambient' | 'anc';
  ambientLevel: number;
  micSidetone: number;
  micMuted: boolean;
}

export interface AudioBalanceState {
  /** -100 = full Game, 0 = Balanced, +100 = full Chat */
  balance: number;
  gameChannelLabel: string;
  chatChannelLabel: string;
}

export interface EqBand {
  frequencyHz: number;
  label: string;
  gainDb: number;
}

export interface EqState {
  presetName: string;
  presets: string[];
  minDb: number;
  maxDb: number;
  bands: EqBand[];
}

export interface VcpControl {
  code: string;
  name: string;
  value: number;
  min: number;
  max: number;
  unit?: string;
  access: CapabilityAccess;
  health: CapabilityHealth;
  note?: string;
  enumOptions?: { value: number; label: string }[];
}

export interface DisplayDdcState {
  protocol: string;
  capabilitiesFlagsRaw: string;
  controls: VcpControl[];
  hasDegradedControls: boolean;
}

export interface TelemetryMetric {
  decimals: 0 | 1;
  id: string;
  label: string;
  value: number;
  unit: string;
  min: number;
  max: number;
  warnThreshold?: number;
  history: number[];
  group: 'thermal' | 'power' | 'clock' | 'fan' | 'memory';
}

export interface TelemetryState {
  provider: string;
  pollIntervalMs: number;
  metrics: TelemetryMetric[];
}

export interface FanCurvePoint {
  tempC: number;
  dutyPercent: number;
}

export interface FanChannel {
  id: string;
  name: string;
  isPump: boolean;
  currentRpm: number;
  currentDuty: number;
  hardwareAuto: boolean;
  points: FanCurvePoint[];
}

export interface FanCurveState {
  watchdogActive: boolean;
  watchdogTimeoutSec: number;
  safetyGatesPassed: number;
  safetyGatesTotal: number;
  channels: FanChannel[];
}

export interface AudioEndpoint {
  id: string;
  name: string;
  category: 'studio-monitor' | 'headset-game' | 'headset-chat' | 'hdmi' | 'interface';
  isDefaultPlayback: boolean;
  isDefaultComm: boolean;
  volumePercent: number;
  muted: boolean;
  sampleRateLabel: string;
  readOnlyGuard?: string;
}

export interface AudioRoutingState {
  policyConfigGateEnabled: boolean;
  endpoints: AudioEndpoint[];
}

export interface DisplayNode {
  id: string;
  name: string;
  connector: string;
  resolution: string;
  refreshHz: number;
  x: number;
  y: number;
  width: number;
  height: number;
  primary: boolean;
  active: boolean;
  hdrEnabled: boolean;
  hdrSupported: boolean;
  isVirtual?: boolean;
}

export interface DisplayPreset {
  id: string;
  name: string;
  description: string;
  activeDisplayIds: string[];
  primaryDisplayId: string;
}

export interface DisplayTopologyState {
  activePresetId: string;
  presets: DisplayPreset[];
  displays: DisplayNode[];
  pendingRollbackSeconds: number | null;
  previousPresetId: string | null;
  remoteStreamDetected: boolean;
}

export interface GamepadTuningState {
  leftTriggerMode: 'off' | 'rigid' | 'pulse' | 'hair-trigger';
  rightTriggerMode: 'off' | 'rigid' | 'pulse' | 'hair-trigger';
  leftDeadzonePercent: number;
  rightDeadzonePercent: number;
  rumbleIntensity: number;
  stickCurve: 'default' | 'quick' | 'precise' | 'steady';
}

export interface RgbZone {
  id: string;
  name: string;
  ledCount: number;
  colorHex: string;
  mode: string;
}

export interface RgbState {
  bridgeStatus: 'connected' | 'standby' | 'disconnected';
  bridgeName: string;
  handleNote: string;
  zones: RgbZone[];
}
