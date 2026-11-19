import { defineConfig } from '@vben/eslint-config';

/**
 * 禁止"模块内部引用自身 barrel(@/<dir>)"。
 *
 * 例如 src/utils 下的文件不应 `import { cn } from '@/utils'`,
 * 因为 @/utils 又会 re-export 该文件,形成 文件 -> barrel -> 文件 的循环依赖,
 * 在涉及 enum / 常量初始化顺序时可能出现运行时 undefined。
 *
 * 正确做法:改用相对路径(如 './cn'、'../helpers')或直接引用真实源模块
 * (如 '@/core/ui/popup')。
 *
 * 注:使用 no-restricted-imports 的 paths(精确匹配),仅禁止 barrel 本身
 * (@/utils),不影响深层路径(@/utils/http、@/api/common 等)。
 */
const selfBarrelDirs = [
  'api',
  'components',
  'constants',
  'hooks',
  'icons',
  'layouts',
  'locales',
  'router',
  'stores',
  'styles',
  'types',
  'utils',
];

const noSelfBarrelImport = selfBarrelDirs.map((dir) => ({
  files: [`src/${dir}/**`],
  rules: {
    'no-restricted-imports': [
      'error',
      {
        paths: [
          {
            name: `@/${dir}`,
            message: `禁止在 @/${dir} 内部引用自身 barrel,请改用相对路径或直接引用真实源模块,避免循环依赖。`,
          },
        ],
      },
    ],
  },
}));

/**
 * 工作流设计器引擎层 vendored 上游源码（见 designer/core/UPSTREAM.md）：
 * 上游为非严格模式 + 自有排版风格,仅豁免风格/排序类规则,
 * 行为由契约单测锁定;胶水层与 node-view-registry 不在豁免范围。
 */
const wfVendoredEngine = {
  files: [
    'src/views/workflow/components/designer/core/tool.ts',
    'src/views/workflow/components/designer/core/theme-config.ts',
    'src/views/workflow/components/designer/core/nodes/classics/*.ts',
    'src/views/workflow/components/designer/core/nodes/mimic/*.ts',
    '!src/views/workflow/components/designer/core/nodes/mimic/node-view-registry.ts',
  ],
  rules: {
    '@typescript-eslint/ban-ts-comment': 'off',
    '@typescript-eslint/no-non-null-assertion': 'off',
    'no-var': 'off',
    'object-shorthand': 'off',
    'perfectionist/sort-array-includes': 'off',
    'perfectionist/sort-classes': 'off',
    'perfectionist/sort-imports': 'off',
    'perfectionist/sort-named-imports': 'off',
    'perfectionist/sort-object-types': 'off',
    'prefer-const': 'off',
    'unused-imports/no-unused-vars': 'off',
  },
};

export default defineConfig([...noSelfBarrelImport, wfVendoredEngine]);
