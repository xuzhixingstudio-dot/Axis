import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import { test } from 'node:test';

// Use Node's TypeScript loader with the same extensionless source imports as Vite.
registerHooks({
  resolve(name, context, next) {
    return next(name.startsWith('.') && !/\.\w+$/.test(name) ? name + '.ts' : name, context);
  }
});
const { MockSandboxIpcClient } = await import('./sandboxClient.ts');
const { isCapabilityDegraded, isCapabilityWritable, maintenanceVendors } = await import('@unihub/shared');
const mouse = 'dev-pointer-01', monitor = 'dev-display-01', audio = 'dev-session-audio';
const screen = 'dev-session-display', headset = 'dev-headset-01', board = 'dev-system-01';
const device = (s, id) => s.devices.find(d => d.id === id);
const cap = (s, id, key) => device(s, id).capabilities.find(c => c.id === key);
const state = (s, id, key) => cap(s, id, key).state;
const controls = s => state(s, monitor, 'displayDdc').controls;
const topology = s => state(s, screen, 'displayTopology');
const endpoints = s => state(s, audio, 'audioRouting').endpoints;
const playback = s => endpoints(s).find(e => e.isDefaultPlayback).id;
const hz = s => state(s, mouse, 'pollingRate').currentHz;
const write = (c, deviceId, capabilityId, patch) => c.mutateCapability({ deviceId, capabilityId, patch });
const preset = (c, presetId) => write(c, screen, 'displayTopology', { presetId });
const rate = (c, currentHz) => write(c, mouse, 'pollingRate', { currentHz });
function timed(t) {
  t.mock.timers.enable({ apis: ['Date', 'setInterval'] });
  globalThis.window = globalThis;
  t.after(() => { delete globalThis.window; });
  return new MockSandboxIpcClient();
}

test('1. vendor/global transitions, release, observer and degraded locks survive restore', async () => {
  const c = new MockSandboxIpcClient();
  await c.toggleDeviceHandle(headset);
  await c.setMaintenanceMode('vendor', 'sony');
  const m = (await c.getSnapshot()).runtime.maintenance;
  assert.equal((await rate(c, 1000)).ok, true);
  assert.ok(isCapabilityWritable(cap(await c.getSnapshot(), mouse, 'pollingRate'), 'acquired', m.active));
  assert.equal((await c.pullResyncDevice(headset)).ok, false);
  await c.simulateReadbackMismatch(mouse, 'pollingRate');
  await c.restoreAllBaselines();
  const s = await c.getSnapshot();
  assert.deepEqual(s.runtime.maintenance, m);
  assert.equal(device(s, headset).handleState, 'maintenance-locked');
  assert.equal(controls(s)[0].value, 82);
  assert.equal(hz(s), 1000);
  const f = cap(s, mouse, 'pollingRate');
  assert.deepEqual([f.access, f.health], ['read', 'degraded']);
  await c.setMaintenanceMode('global');
  assert.ok((await c.getSnapshot()).devices.every(d => d.handleState === 'maintenance-locked'));
  assert.equal((await c.activateScene('scene-cinema')).ok, false);
  await c.setMaintenanceMode('vendor', 'msi');
  assert.equal(device(await c.getSnapshot(), headset).handleState, 'released');
  await c.setMaintenanceMode('none');
  await c.restoreAllBaselines();
  assert.equal(device(await c.getSnapshot(), board).handleState, 'read-only-observer');
  assert.equal(device(await c.getSnapshot(), headset).handleState, 'released');
  assert.equal((await rate(c, 4000)).ok, false);
});
test('2. stale controls cannot unlock VCP, invalid batch is atomic, healthy siblings remain usable', async () => {
  const c = new MockSandboxIpcClient();
  const old = controls(await c.getSnapshot());
  const ddc = patch => write(c, monitor, 'displayDdc', patch);
  await c.simulateReadbackMismatch(monitor, 'displayDdc', '0x10');
  old[1].value = 60;
  assert.ok((await ddc({ controls: old })).ok);
  old[0].value = 10;
  old[1].value = 20;
  assert.equal((await ddc({ controls: old })).ok, false);
  for (const [code, value] of [['0x10', 20], ['0xD6', 2], ['0x12', 101], ['0x60', 16], ['bad', 5]]) {
    assert.equal((await ddc({ vcpUpdate: { code, value } })).ok, false);
  }
  assert.equal((await ddc({ controls: old.slice(1) })).ok, false);
  assert.equal(controls(await c.getSnapshot())[1].value, 60);
  assert.equal((await c.activateScene('scene-studio')).ok, false);
  await c.restoreAllBaselines();
  const s = await c.getSnapshot();
  assert.ok(isCapabilityDegraded(cap(s, monitor, 'displayDdc')));
  assert.equal(controls(s)[1].value, 75);
  const v = controls(s)[0];
  assert.deepEqual([v.access, v.health, v.value], ['read', 'degraded', 82]);
  assert.ok(s.diffs.some(d => d.source === 'readback-degrade'));
});
test('3. real initial pull, repeated edits, per-value and full restore for all capability families', async () => {
  const c = new MockSandboxIpcClient();
  const [d] = (await c.getSnapshot()).diffs;
  assert.deepEqual([d.fieldLabel, d.baselineValue, d.currentValue], ['亮度 · VCP 0x10', '100%', '82%']);
  await c.restoreBaselineEntry(d.id);
  const base = await c.getSnapshot();
  assert.equal(controls(base)[0].value, 100);
  assert.equal(base.diffs.length, 0);
  const stages = structuredClone(state(base, mouse, 'dpi').stages);
  stages[1].value = 900;
  const bands = structuredClone(state(base, headset, 'eq').bands);
  bands[0].gainDb = 4;
  const eps = structuredClone(endpoints(base));
  eps[0].volumePercent = 33;
  eps[1].muted = true;
  const edits = [
    [mouse, 'dpi', { stages, activeStageIndex: 0 }], [mouse, 'pollingRate', { currentHz: 500 }],
    [mouse, 'mouseSensor', { lodMm: 2 }], [mouse, 'powerManagement', { idleSleepMinutes: 3 }],
    [headset, 'anc', { mode: 'ambient' }], [headset, 'audioBalance', { balance: 30 }],
    [headset, 'eq', { presetName: 'Custom', bands }], [audio, 'audioRouting', { endpoints: eps }],
    [audio, 'audioRouting', { setDefaultCommId: 'ep-h9-chat', setDefaultPlaybackId: 'ep-h9-game' }],
    ['dev-controller-01', 'gamepadTuning', { rightTriggerMode: 'pulse' }],
    [monitor, 'displayDdc', { vcpUpdate: { code: '0x10', value: 22 } }]
  ];
  for (const all of [false, true]) {
    for (const args of edits) assert.ok((await write(c, ...args)).ok);
    await rate(c, 1000);
    const diffs = (await c.getSnapshot()).diffs;
    assert.equal(diffs.length, 15);
    assert.equal(diffs.find(d => d.capabilityId === 'pollingRate').baselineValue, '4000 Hz');
    for (const entry of diffs) {
      assert.match(entry.fieldLabel, /[\u4e00-\u9fff].*·/);
      assert.doesNotMatch([entry.fieldLabel, entry.baselineValue, entry.currentValue].join(" "), /Baseline|Updated|rightTriggerMode/);
    }
    if (all) await c.restoreAllBaselines();
    else for (const entry of diffs) await c.restoreBaselineEntry(entry.id);
    const restored = await c.getSnapshot();
    assert.equal(restored.diffs.length, 0);
    for (const [id, key] of edits) assert.deepEqual(state(restored, id, key), state(base, id, key));
  }
});

test('4. confirmed HDR and layout survive rapid switches, timeout, manual revert and HDR-only timeout', async t => {
  const c = timed(t);
  await preset(c, 'dual-oled');
  const displays = topology(await c.getSnapshot()).displays;
  displays[0].hdrEnabled = true;
  assert.ok((await write(c, screen, 'displayTopology', { displays })).ok);
  await c.confirmDisplayTopology();
  const confirmed = await c.getSnapshot();
  await preset(c, 'tv-cinema');
  t.mock.timers.tick(5000);
  await preset(c, 'remote-stealth');
  t.mock.timers.tick(14000);
  assert.equal(topology(await c.getSnapshot()).pendingRollbackSeconds, 1);
  t.mock.timers.tick(1000);
  assert.deepEqual(topology(await c.getSnapshot()), topology(confirmed));
  assert.deepEqual((await c.getSnapshot()).diffs, confirmed.diffs);
  await preset(c, 'desk-primary');
  await c.revertDisplayTopology();
  assert.deepEqual(topology(await c.getSnapshot()), topology(confirmed));
  await write(c, screen, 'displayTopology', { hdrUpdate: { id: 'disp-m10s', enabled: false } });
  assert.equal(topology(await c.getSnapshot()).pendingRollbackSeconds, 15);
  t.mock.timers.tick(15000);
  assert.deepEqual(topology(await c.getSnapshot()), topology(confirmed));
  await c.restoreAllBaselines();
  await c.confirmDisplayTopology();
  assert.equal(topology(await c.getSnapshot()).activePresetId, 'desk-primary');
  assert.equal(topology(await c.getSnapshot()).displays[0].hdrEnabled, false);
});

test('5. cinema, remote, studio, FPS, scene exit and explicit user override', async t => {
  const c = timed(t);
  const base = await c.getSnapshot();
  await c.activateScene('scene-cinema');
  let s = await c.getSnapshot();
  assert.equal(topology(s).pendingRollbackSeconds, 15);
  assert.equal(topology(s).displays.find(d => d.primary).id, 'disp-lg-tv');
  assert.equal(playback(s), 'ep-nv-hdmi');
  assert.equal(endpoints(s).find(e => e.isDefaultPlayback).muted, false);
  t.mock.timers.tick(15000);
  assert.deepEqual(endpoints(await c.getSnapshot()), endpoints(base));
  assert.deepEqual(topology(await c.getSnapshot()), topology(base));
  await c.activateScene('scene-remote');
  assert.equal(topology(await c.getSnapshot()).displays.find(d => d.primary).id, 'disp-gv');
  await c.activateScene('scene-studio');
  s = await c.getSnapshot();
  assert.equal(controls(s)[0].value, 65);
  assert.equal(playback(s), 'ep-genelec');
  assert.equal(endpoints(s).find(e => e.isDefaultComm).id, 'ep-mt48');
  await rate(c, 500);
  const stages = state(s, mouse, 'dpi').stages;
  stages[1].value = 1200;
  await write(c, mouse, 'dpi', { stages, activeStageIndex: 0 });
  const bands = state(s, headset, 'eq').bands;
  bands[0].gainDb = 5;
  await write(c, headset, 'eq', { presetName: 'Custom', bands });
  await c.activateScene('scene-fps');
  s = await c.getSnapshot();
  assert.equal(controls(s)[0].value, 82);
  assert.equal(hz(s), 4000);
  assert.equal(playback(s), 'ep-h9-game');
  assert.deepEqual(state(s, headset, 'eq'), state(base, headset, 'eq'));
  assert.deepEqual(state(s, mouse, 'dpi'), state(base, mouse, 'dpi'));
  assert.ok(s.runtime.competitiveMode && s.runtime.thermalWatchdogActive);
  await rate(c, 2000);
  await c.deactivateScene();
  s = await c.getSnapshot();
  assert.equal(hz(s), 2000);
  assert.deepEqual(state(s, headset, 'eq').bands, bands);
  assert.deepEqual(state(s, mouse, 'dpi').stages, stages);
  assert.equal(playback(s), playback(base));
  assert.equal(s.runtime.competitiveMode, false);
});

test('7. brand scopes are derived and HUD names need no rewriting', async () => {
  const { devices } = await new MockSandboxIpcClient().getSnapshot();
  assert.ok(devices.every(d => d.shortName && d.vendorLabel && !/WinRing0|SetControl/.test(d.notes)));
  assert.deepEqual(maintenanceVendors(devices).map(v => v.key), ['razer', 'sony', 'gigabyte', 'msi']);
  assert.deepEqual(maintenanceVendors([{ vendorKey: 'new', vendorLabel: 'Test' }]), [{ key: 'new', label: 'Test' }]);
});

test('8. actual timer cadence, paused observer, precision and thermal watchdog', async t => {
  const c = timed(t);
  const metrics = (s, id = board) => state(s, id, 'telemetry').metrics;
  const initial = await c.getSnapshot();
  for (const id of [board, 'dev-gpu-01']) for (const m of metrics(initial, id)) {
    assert.equal(m.decimals, ['°C', 'GB'].includes(m.unit) ? 1 : 0);
  }
  const count = async () => metrics(await c.getSnapshot())[0].history.length;
  const n = await count();
  t.mock.timers.tick(1099);
  assert.equal(await count(), n);
  t.mock.timers.tick(1);
  await c.setCompetitiveMode(true);
  t.mock.timers.tick(2499);
  assert.equal(await count(), n + 1);
  t.mock.timers.tick(1);
  assert.equal(await count(), n + 2);
  assert.ok((await c.getSnapshot()).runtime.thermalWatchdogActive);
  await c.setCompetitiveMode(false);
  t.mock.timers.tick(1100);
  assert.equal(await count(), n + 3);
  await c.setMaintenanceMode('vendor', 'msi');
  const paused = await c.getSnapshot();
  t.mock.timers.tick(3300);
  const later = await c.getSnapshot();
  assert.deepEqual(metrics(later), metrics(paused));
  assert.notDeepEqual(metrics(later, 'dev-gpu-01'), metrics(paused, 'dev-gpu-01'));
});

test('scene and baseline paths respect vendor boundaries, late locks and pending layout', async t => {
  const c = timed(t);
  await c.setMaintenanceMode('vendor', 'sony');
  assert.equal((await c.activateScene('scene-studio')).ok, false);
  assert.ok((await c.activateScene('scene-cinema')).ok);
  assert.equal(playback(await c.getSnapshot()), 'ep-nv-hdmi');
  await c.setMaintenanceMode('global');
  const locked = await c.getSnapshot();
  assert.equal(topology(locked).pendingRollbackSeconds, null);
  assert.equal(topology(locked).activePresetId, 'desk-primary');
  assert.equal(playback(locked), 'ep-genelec');
  await c.restoreAllBaselines();
  t.mock.timers.tick(16000);
  assert.deepEqual(await c.getSnapshot(), locked);
  await c.setMaintenanceMode('none');
  await c.activateScene('scene-studio');
  await c.simulateReadbackMismatch(monitor, 'displayDdc', '0x10');
  assert.match((await c.deactivateScene()).message, /跳过.*亮度.*降级只读锁/);
  const diff = (await c.getSnapshot()).diffs.find(d => d.source !== 'readback-degrade');
  assert.match((await c.restoreBaselineEntry(diff.id)).message, /跳过.*亮度.*降级只读锁/);
  assert.equal(controls(await c.getSnapshot())[0].value, 65);
  assert.equal(controls(await c.getSnapshot())[0].access, 'read');
  await preset(c, 'tv-cinema');
  await c.restoreAllBaselines();
  assert.equal(topology(await c.getSnapshot()).pendingRollbackSeconds, null);
});

test('studio sets both defaults, restores prior choices and preserves unrelated edits', async () => {
  const c = new MockSandboxIpcClient();
  await write(c, audio, 'audioRouting', { setDefaultPlaybackId: 'ep-h9-game', setDefaultCommId: 'ep-h9-chat' });
  const before = await c.getSnapshot();
  await c.activateScene('scene-studio');
  assert.equal(playback(await c.getSnapshot()), 'ep-genelec');
  assert.equal(endpoints(await c.getSnapshot()).find(e => e.isDefaultComm).id, 'ep-mt48');
  await rate(c, 500);
  await c.deactivateScene();
  const after = await c.getSnapshot();
  assert.deepEqual(endpoints(after), endpoints(before));
  assert.deepEqual(controls(after), controls(before));
  assert.equal(hz(after), 500);
});
for (const action of ['撤销', '超时', '确认']) test(action + '双屏后退出影院', async t => {
  const c = timed(t);
  await c.activateScene('scene-cinema');
  await c.confirmDisplayTopology();
  assert.ok((await preset(c, 'dual-oled')).ok);
  if (action === '超时') t.mock.timers.tick(15000);
  else if (action === '确认') await c.confirmDisplayTopology();
  else await c.revertDisplayTopology();
  const result = await c.deactivateScene();
  assert.equal(topology(await c.getSnapshot()).activePresetId, action === '确认' ? 'dual-oled' : 'desk-primary');
  assert.equal(/显示拓扑待确认.*15s/.test(result.message), action !== '确认');
});

test('Sony 维护锁阻止监听亮度回滚与基线还原', async () => {
  const c = new MockSandboxIpcClient();
  await c.activateScene('scene-studio');
  await c.setMaintenanceMode('vendor', 'sony');
  const id = monitor + '/displayDdc/0x10';
  for (const r of [await c.deactivateScene(), await c.restoreBaselineEntry(id), await c.restoreAllBaselines()]) {
    assert.equal(r.ok, false);
    assert.match(r.message, /跳过.*M10S.*亮度.*维护锁/);
  }
  assert.equal(controls(await c.getSnapshot())[0].value, 65);
});
