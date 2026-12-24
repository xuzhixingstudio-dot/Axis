import assert from 'node:assert/strict';
import { test } from 'node:test';
import rules from '../../../../.dependency-cruiser.cjs';

test('6. brand segment and camel-case boundary rules include isolated files', () => {
  for (const orphan of [true, false]) {
    const rule = rules.forbidden.find(r => r.from.orphan === orphan);
    const match = path => new RegExp(rule.from.path).test('ui/web/src/components/' + path + '.tsx');
    for (const name of ['Sony', 'sony', 'SonyPanel', 'RazerSettings', 'useSonyPanel', 'SoNyCard']) assert.ok(match(name));
    for (const name of ['Progress', 'ProgramCard', 'Dialog', 'Sensor']) assert.ok(!match(name));
  }
});
