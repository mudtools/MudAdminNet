const createChunkMatcher = (patterns: string[]) => {
  return (id: string) => {
    const normalizedId = id.includes('\\') ? id.replaceAll('\\', '/') : id;
    return patterns.some((pattern) => normalizedId.includes(pattern));
  };
};

const APP_VIEWS_MERGE_THRESHOLD = 12 * 1024;

// 将包名/作用域展开为 pnpm 虚拟目录与提升后真实目录两种匹配前缀
// 作用域: '@vue'           → '/node_modules/.pnpm/@vue+'  '/node_modules/@vue/'
// 包名:   'vue' | '@a/b'   → '/node_modules/.pnpm/vue@'   '/node_modules/vue/'
const fromPnpm = (...specs: string[]) =>
  specs.flatMap((spec) =>
    spec.startsWith('@') && !spec.includes('/')
      ? [`/node_modules/.pnpm/${spec}+`, `/node_modules/${spec}/`]
      : [
          `/node_modules/.pnpm/${spec.replaceAll('/', '+')}@`,
          `/node_modules/${spec}/`,
        ],
  );

// antdv-next 各子模块构建产物目录
const fromAntdvDist = (...names: string[]) =>
  names.map((name) => `/node_modules/antdv-next/dist/${name}/`);

const matchAntdvNextIconsChunk = createChunkMatcher(
  fromPnpm('@ant-design/icons-svg', '@antdv-next/icons'),
);
const matchAntdvNextThemeChunk = createChunkMatcher([
  ...fromPnpm(
    '@ant-design/colors',
    '@ant-design/fast-color',
    '@antdv-next/cssinjs',
  ),
  ...fromAntdvDist('config-provider', 'locale', 'style', 'theme'),
]);
const matchAntdvNextFormChunk = createChunkMatcher(
  fromAntdvDist(
    'checkbox',
    'color-picker',
    'form',
    'input-number',
    'input',
    'select',
    'slider',
    'switch',
  ),
);
// 仅业务页面使用的表单组件，不进首屏
const matchAntdvNextFormExtChunk = createChunkMatcher(
  fromAntdvDist(
    'auto-complete',
    'calendar',
    'cascader',
    'date-picker',
    'mentions',
    'radio',
    'rate',
    'time-picker',
    'transfer',
    'tree-select',
    'upload',
  ),
);
const matchAntdvNextOverlayChunk = createChunkMatcher(
  fromAntdvDist(
    'drawer',
    'dropdown',
    'message',
    'modal',
    'notification',
    'popconfirm',
    'popover',
    'tooltip',
    'tour',
  ),
);
const matchAntdvNextDataChunk = createChunkMatcher(
  fromAntdvDist(
    'avatar',
    'badge',
    'card',
    'descriptions',
    'empty',
    'image',
    'list',
    'pagination',
    'progress',
    'qrcode',
    'skeleton',
    'statistic',
    'table',
    'tag',
    'timeline',
    'tree',
  ),
);
const matchAntdvNextLayoutChunk = createChunkMatcher(
  fromAntdvDist(
    'affix',
    'alert',
    'anchor',
    'app',
    'border-beam',
    'breadcrumb',
    'button',
    'carousel',
    'collapse',
    'divider',
    'flex',
    'float-button',
    'grid',
    'layout',
    'masonry',
    'menu',
    'result',
    'segmented',
    'space',
    'spin',
    'splitter',
    'steps',
    'tabs',
    'typography',
    'watermark',
  ),
);
const matchAntdvNextChunk = createChunkMatcher(['antdv-next']);
// 业务端专用：把表格/描述列表等重组件从首屏 data 组剥离
const matchAntdvNextTableChunk = createChunkMatcher(
  fromAntdvDist(
    'descriptions',
    'image',
    'list',
    'pagination',
    'progress',
    'qrcode',
    'skeleton',
    'table',
    'timeline',
    'tree',
  ),
);
const matchAntdvNextSharedChunk = createChunkMatcher([
  '/node_modules/.pnpm/antdv-next@',
  ...fromPnpm('@v-c'),
]);
const matchAntdvNextMarkdownChunk = createChunkMatcher(
  fromPnpm('@antdv-next/x-markdown'),
);
// @form-create/antdv-next 的 id 同样包含 "antdv-next"，必须先排除，
// 否则会被 antdv-vendor（优先级 47）抢走，把仅懒加载的表单渲染器钉进首屏。
const matchFormCreateChunk = createChunkMatcher([
  '/node_modules/@form-create/',
  '/node_modules/.pnpm/@form-create+',
  'form-create-antd-designer-next',
]);
// 业务端拆分 antd 时，每一组都要排除 form-create / x-markdown，避免被高优先级组抢走
const guardAntdvGroup = (matcher: (id: string) => boolean) => (id: string) =>
  !matchFormCreateChunk(id) && !matchAntdvNextMarkdownChunk(id) && matcher(id);
const matchAntdvNextVendorChunk = (id: string) =>
  guardAntdvGroup(
    (moduleId: string) =>
      matchAntdvNextIconsChunk(moduleId) ||
      matchAntdvNextThemeChunk(moduleId) ||
      matchAntdvNextFormChunk(moduleId) ||
      matchAntdvNextOverlayChunk(moduleId) ||
      matchAntdvNextDataChunk(moduleId) ||
      matchAntdvNextLayoutChunk(moduleId) ||
      matchAntdvNextFormExtChunk(moduleId) ||
      matchAntdvNextSharedChunk(moduleId) ||
      matchAntdvNextChunk(moduleId),
  )(id);
const matchFrameworkChunk = createChunkMatcher(
  fromPnpm(
    '@vue',
    '@vueuse',
    'pinia',
    'pinia-plugin-persistedstate',
    'vue-router',
    'vue',
  ),
);
// 重型第三方库 vendor 分组。注意优先级分两档(见下方 groups):
// - crypto/utils 等首屏依赖 → 高优先级,先 claim 独占 chunk;
// - editor/chart/vxe/codemirror/jsoneditor/motion 仅懒加载路由用 → 低优先级,
//   让首屏共享依赖先被高优先级组占走,避免其借递归把首屏依赖顺进重型 chunk。
const matchVxeVendorChunk = createChunkMatcher([
  ...fromPnpm('vxe-table', 'vxe-pc-ui', '@vxe-ui', 'xe-utils', 'dom-zindex'),
  '/src/components/vxe-table/',
  // grid 封装已下沉 @mud/ui/grid（业务端不引用）
  '/src/ui/grid/',
]);
const matchChartVendorChunk = createChunkMatcher(
  fromPnpm('echarts', 'zrender'),
);
const matchEditorVendorChunk = createChunkMatcher([
  'prosemirror-',
  '@tiptap/',
  'linkifyjs',
  '/src/components/tiptap/',
]);
const matchCodemirrorVendorChunk = createChunkMatcher(
  fromPnpm('@codemirror', '@lezer'),
);
const matchJsoneditorVendorChunk = createChunkMatcher(
  fromPnpm(
    'vanilla-jsoneditor',
    'json-editor-vue',
    'jsonpath-plus',
    'jmespath',
  ),
);
const matchCryptoVendorChunk = createChunkMatcher(
  fromPnpm('crypto-js', 'jsencrypt', 'sm-crypto'),
);
// 在线表单渲染器：审批页/发起页按需加载，绝不进首屏
const matchFormCreateRenderChunk = createChunkMatcher([
  ...fromPnpm(
    '@form-create/antdv-next',
    '@form-create/core',
    '@form-create/utils',
  ),
  '/node_modules/@form-create/component-',
]);
// 在线表单设计器：仅表单设计页加载（含拖拽/签名/美化等辅助依赖）
const matchFormCreateDesignerChunk = createChunkMatcher(
  fromPnpm(
    'form-create-antd-designer-next',
    'vuedraggable',
    'signature_pad',
    'js-beautify',
    'marked',
  ),
);
const matchMotionVendorChunk = createChunkMatcher(fromPnpm('motion-v'));
// AI 对话的 Mermaid 图表明明只在懒加载路由里动态 import，独立成组避免被
// app-views(1) 吸收；优先级必须低于所有首屏组，保证不把 Vue/antdv 递归带进首屏。
// 注意：katex（数学公式）与 elkjs（elk 布局）是 Mermaid 内部的动态 import，
// 不并入本组，交给 Rolldown 单独切分，只有真正用到时才下载。
const matchMermaidVendorChunk = createChunkMatcher(
  fromPnpm(
    'mermaid',
    '@mermaid-js',
    '@braintree/sanitize-url',
    '@iconify/utils',
    '@upsetjs/venn.js',
    'chevrotain',
    'cytoscape',
    'cytoscape-cose-bilkent',
    'cytoscape-fcose',
    'd3',
    'd3-sankey',
    'dagre-d3-es',
    'khroma',
    'roughjs',
    'ts-dedent',
  ),
);
// mermaid 与在线表单设计器都会用到 marked：单独成组，避免互相把对方的
// 重型 chunk 拖进自己的路由。
const matchMarkedVendorChunk = createChunkMatcher(fromPnpm('marked'));
const matchVbenCoreChunk = createChunkMatcher([
  '/src/core/shared/',
  '/src/styles/design/',
  '/src/core/composables/',
  '/src/core/ui/',
  '/src/constants/',
  '/src/styles/',
  '/src/types/',
  '/src/utils/',
]);
const matchVbenCommonUiAuthChunk = createChunkMatcher([
  '/src/effects/common-ui/ui/authentication/',
  '/src/components/fallback/',
]);
const matchVbenCommonUiDashboardChunk = createChunkMatcher([
  '/src/effects/common-ui/ui/about/',
  '/src/effects/common-ui/ui/dashboard/',
  '/src/effects/common-ui/ui/profile/',
]);
const matchVbenCommonUiCaptchaChunk = createChunkMatcher([
  '/src/effects/common-ui/components/captcha/',
]);
const matchVbenCommonUiEditorChunk = createChunkMatcher([
  '/src/effects/common-ui/components/code-mirror/',
  '/src/components/json-preview/',
  '/src/effects/common-ui/components/json-viewer/',
  '/src/effects/common-ui/components/markdown/',
  '/src/effects/common-ui/components/tippy/',
]);
const matchVbenCommonUiWidgetsChunk = createChunkMatcher([
  '/src/components/loading/',
  '/src/components/page/',
]);
const matchVbenIconsChunk = createChunkMatcher(['/src/icons/']);
const matchVbenLayoutChunk = createChunkMatcher([
  '/src/components/access/',
  '/src/hooks/',
  '/src/effects/layouts/',
]);
const matchVbenStateChunk = createChunkMatcher([
  '/src/core/preferences/',
  '/src/locales/',
  '/src/stores/',
]);
const matchVbenRequestChunk = createChunkMatcher(['/src/effects/request/']);
const matchUtilsVendorChunk = createChunkMatcher(
  fromPnpm(
    '@alova/adapter-axios',
    '@ctrl/tinycolor',
    '@iconify/vue',
    '@intlify',
    'alova',
    'async-validator',
    'axios',
    'lodash-es',
    'lz-string',
    'mitt',
    'nprogress',
    'qs',
    'secure-ls',
    'uuid',
    'zod',
  ),
);
// dayjs 必须独立成首屏 vendor:i18n/notify 等首屏模块静态依赖它,
// 但 date-picker/picker(form-ext)也大量 import dayjs。若不单独高优先级 claim,
// rolldown 会按"消费方聚类"把 dayjs 拉进 form-ext,反过来把整个 form-ext 钉进首屏。
const matchDayjsVendorChunk = createChunkMatcher(fromPnpm('dayjs'));
// 仅在懒加载页面使用的工具库，独立拆包避免污染首屏 utils-vendor
const matchLazyUtilsVendorChunk = createChunkMatcher(
  fromPnpm(
    'cropperjs',
    'vue-json-pretty',
    'vanilla-jsoneditor',
    'json-editor-vue',
    'jsonpath-plus',
    'jmespath',
  ),
);
const matchAppAuthChunk = createChunkMatcher([
  '/src/api/core/auth',
  '/src/api/core/captcha',
  '/src/layouts/auth.vue',
  '/src/layouts/authentication/',
  '/src/views/_core/authentication/',
  '/src/views/_core/oauth-common',
  '/src/views/_core/social-callback/',
]);
const matchAppLocaleChunk = createChunkMatcher(['/src/locales/']);
const matchAppWorkflowComponentsChunk = createChunkMatcher([
  '/src/views/workflow/components/approval-',
  '/src/views/workflow/components/flow-preview.vue',
  '/src/views/workflow/components/user-select-',
]);
const matchAppViewsChunk = createChunkMatcher(['/src/views/']);

function createAntdvGroups(profile?: 'biz' | 'default') {
  if (profile !== 'biz') {
    return [
      {
        name: 'antdv-vendor',
        priority: 47,
        test: matchAntdvNextVendorChunk,
      },
    ];
  }
  // 业务端：按组件族拆分 antd，首屏只 preload 入口真正静态依赖的族，
  // 表格/表单扩展等仅懒加载页面使用的族按路由加载。
  return [
    {
      name: 'antdv-theme',
      priority: 50,
      test: guardAntdvGroup(matchAntdvNextThemeChunk),
    },
    {
      name: 'antdv-icons',
      priority: 49,
      test: guardAntdvGroup(matchAntdvNextIconsChunk),
    },
    {
      // 必须高于 antdv-data，否则 table/descriptions 会被 data 组先 claim
      name: 'antdv-table',
      priority: 48,
      test: guardAntdvGroup(matchAntdvNextTableChunk),
    },
    {
      name: 'antdv-layout',
      priority: 47,
      test: guardAntdvGroup(matchAntdvNextLayoutChunk),
    },
    {
      name: 'antdv-overlay',
      priority: 46,
      test: guardAntdvGroup(matchAntdvNextOverlayChunk),
    },
    {
      name: 'antdv-form',
      priority: 45,
      test: guardAntdvGroup(matchAntdvNextFormChunk),
    },
    {
      name: 'antdv-data',
      priority: 44,
      test: guardAntdvGroup(matchAntdvNextDataChunk),
    },
    {
      name: 'antdv-form-ext',
      priority: 43,
      test: guardAntdvGroup(matchAntdvNextFormExtChunk),
    },
    {
      name: 'antdv-shared',
      priority: 42,
      test: guardAntdvGroup(matchAntdvNextSharedChunk),
    },
  ];
}

function createApplicationCodeSplitting(profile?: 'biz' | 'default') {
  return {
    groups: [
      {
        // Vue/runtime 必须最先 claim。否则懒加载库如果优先级更高,
        // 会把 Vue helper 递归带进自己的 chunk,反过来钉到首屏 preload。
        name: 'framework',
        priority: 60,
        test: matchFrameworkChunk,
      },
      {
        // 优先级压过所有 antdv 组件组(icons 47 ~ next 39),
        // 确保 dayjs 被独立 claim 而非被 form-ext 等消费方聚走
        name: 'dayjs-vendor',
        priority: 50,
        test: matchDayjsVendorChunk,
      },
      ...createAntdvGroups(profile),
      {
        // crypto 登录即用,属首屏;高优先级确保其独占 chunk,
        // 不被下方懒加载 vendor 组(递归)顺走或污染
        name: 'crypto-vendor',
        priority: 34,
        test: matchCryptoVendorChunk,
      },
      {
        name: 'vben-core',
        priority: 24,
        test: matchVbenCoreChunk,
      },
      {
        name: 'vben-common-ui-auth',
        priority: 22,
        test: matchVbenCommonUiAuthChunk,
      },
      {
        name: 'vben-common-ui-dashboard',
        priority: 21,
        test: matchVbenCommonUiDashboardChunk,
      },
      {
        name: 'vben-common-ui-captcha',
        priority: 20,
        test: matchVbenCommonUiCaptchaChunk,
      },
      {
        name: 'vben-common-ui-editor',
        priority: 19,
        test: matchVbenCommonUiEditorChunk,
      },
      {
        name: 'vben-common-ui-widgets',
        priority: 18,
        test: matchVbenCommonUiWidgetsChunk,
      },
      {
        name: 'vben-icons',
        priority: 17,
        test: matchVbenIconsChunk,
      },
      {
        name: 'vben-layout',
        priority: 15,
        test: matchVbenLayoutChunk,
      },
      {
        name: 'vben-state',
        priority: 14,
        test: matchVbenStateChunk,
      },
      {
        name: 'vben-request',
        priority: 13,
        test: matchVbenRequestChunk,
      },
      {
        name: 'utils-vendor',
        priority: 31,
        test: matchUtilsVendorChunk,
      },
      {
        name: 'lazy-utils-vendor',
        priority: 6,
        test: matchLazyUtilsVendorChunk,
      },
      {
        // 仅更新日志懒加载使用。必须低于 framework/antdv 组件组,
        // 避免递归抢走 Vue 或 antdv 公共依赖后进入首屏。
        name: 'antdv-x-markdown',
        priority: 5,
        test: matchAntdvNextMarkdownChunk,
      },
      // 以下为"仅懒加载路由使用"的重型 vendor: 优先级必须低于上方所有
      // 首屏组(framework/utils-vendor/crypto-vendor/vben-*),这样首屏共享依赖
      // (core/ui、icons、crypto、axios、lodash、vue-router 等)先被各自高优先级组 claim,
      // 这些组就无法借递归顺走首屏依赖 → 整个重型 chunk 保持懒加载、不进首屏。
      // 同时高于 app-*(2/1),避免被按路由拆分的 app-views/app-core 吸收。
      {
        name: 'editor-vendor',
        priority: 12,
        test: matchEditorVendorChunk,
      },
      {
        name: 'jsoneditor-vendor',
        priority: 11,
        test: matchJsoneditorVendorChunk,
      },
      {
        name: 'codemirror-vendor',
        priority: 10,
        test: matchCodemirrorVendorChunk,
      },
      {
        name: 'chart-vendor',
        priority: 9,
        test: matchChartVendorChunk,
      },
      {
        name: 'vxe-vendor',
        priority: 8,
        test: matchVxeVendorChunk,
      },
      {
        name: 'motion-vendor',
        priority: 7,
        test: matchMotionVendorChunk,
      },
      {
        // 仅 AI 对话图表使用；与 lazy-utils-vendor 同档，但必须高于 app-views
        name: 'mermaid-vendor',
        priority: 6,
        test: matchMermaidVendorChunk,
      },
      {
        name: 'marked-vendor',
        priority: 6,
        test: matchMarkedVendorChunk,
      },
      {
        name: 'form-create-render',
        priority: 6,
        test: matchFormCreateRenderChunk,
      },
      {
        // 设计器只允许在表单设计页出现：优先级低于首屏组与渲染器，
        // 高于 app-views，避免被路由 chunk 吸收后重复打包
        name: 'form-create-designer',
        priority: 2,
        test: matchFormCreateDesignerChunk,
      },
      {
        name: 'app-workflow-components',
        priority: 4,
        test: matchAppWorkflowComponentsChunk,
      },
      {
        name: 'app-auth',
        priority: 4,
        test: matchAppAuthChunk,
      },
      {
        name: 'app-locales',
        priority: 3,
        test: matchAppLocaleChunk,
      },
      {
        entriesAware: true,
        entriesAwareMergeThreshold: APP_VIEWS_MERGE_THRESHOLD,
        name: 'app-views',
        priority: 1,
        test: matchAppViewsChunk,
      },
    ],
  };
}

export { createApplicationCodeSplitting };
