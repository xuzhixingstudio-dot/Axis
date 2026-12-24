// dependency-cruiser takes regex source strings, without flags. Fold the
// brand spelling only, preserving case-sensitive camel-case boundaries.
const brands = 'razer sony inzone gigabyte aorus msi asus rog logitech dualsense genelec neumann ulanzi tcomas lg';
const folded = brands.split(' ').map(name => name.replace(/[a-z]/g, c => `[${c}${c.toUpperCase()}]`)).join('|');
const brandPath = `^ui/web/src(?=/).*(?:[._/-]|[a-z0-9](?=[A-Z]))(?:${folded})(?=[A-Z0-9._/-]|$)`;

/** @type {import('dependency-cruiser').IConfiguration} */
module.exports = {
  forbidden: [
    {
      name: 'no-circular',
      severity: 'error',
      comment: 'Disallow circular dependencies across all layers.',
      from: {},
      to: { circular: true }
    },
    {
      name: 'shared-is-pure',
      severity: 'error',
      comment: 'Layer 1 (shared) must not depend on transport, adapters, core, ui, or host.',
      from: { path: '^shared/' },
      to: { path: '^(transport|adapters|core|ui|host)/' }
    },
    {
      name: 'ui-layer-boundary',
      severity: 'error',
      comment: 'Layer 5 (ui) may only depend on shared and itself — never transport, adapters, core, or host.',
      from: { path: '^ui/' },
      to: { path: '^(transport|adapters|core|host)/' }
    },
    {
      name: 'shared-no-node-builtins',
      severity: 'error',
      from: { path: '^shared/' },
      to: { dependencyTypes: ['core'] }
    },
    {
      name: 'shared-no-node-protocol',
      severity: 'error',
      from: { path: '^shared/' },
      to: { path: '^node:' }
    },
    {
      name: 'no-cross-adapter-import',
      severity: 'error',
      from: { path: '^adapters/([^/]+)/' },
      to: { path: '^adapters/', pathNot: '^adapters/$1/' }
    },
    // Module rules cover both isolated files and files with dependencies.
    ...[true, false].map(orphan => ({
      name: orphan ? 'no-orphan-brand-ui-files' : 'no-brand-specific-ui-files',
      severity: 'error',
      from: { path: brandPath, orphan },
      to: {}
    }))
  ],
  options: {
    exclude: '^(temp|originals|exports|docs|[.]git|ui/web/dist|shared/dist)/|(^|/)(node_modules|[.]vite)/',
    doNotFollow: {
      path: 'node_modules'
    },
    tsPreCompilationDeps: true,
    tsConfig: {
      fileName: 'tsconfig.base.json'
    },
    enhancedResolveOptions: {
      exportsFields: ['exports'],
      conditionNames: ['import', 'require', 'node', 'default', 'types']
    },
    reporterOptions: {
      text: { highlightFocused: true }
    }
  }
};
