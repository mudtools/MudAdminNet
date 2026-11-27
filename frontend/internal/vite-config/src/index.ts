export { defineApplicationConfig, defineConfig } from './config/index.ts';
export {
  loadApplicationPlugins,
  viteArchiverPlugin,
  viteCompressPlugin,
  viteDayjsPlugin,
  viteHtmlPlugin,
  viteVisualizerPlugin,
  viteVxeTableImportsPlugin,
} from './plugins/index.ts';
export type {
  ApplicationPluginOptions,
  ArchiverPluginOptions,
  CommonPluginOptions,
  ConditionPlugin,
  DefineApplicationOptions,
  DefineConfig,
  HtmlPluginOptions,
  PrintPluginOptions,
  VbenViteConfig,
} from './typing.ts';
export { loadAndConvertEnv } from './utils/env.ts';
