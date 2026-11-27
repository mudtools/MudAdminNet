import type { CSSOptions, UserConfig } from 'vite';

import type { DefineApplicationOptions } from '../typing.ts';

import path, { basename, relative } from 'node:path';

import { NodePackageImporter } from 'sass-embedded';
import { defineConfig, loadEnv, mergeConfig } from 'vite';

import { loadApplicationPlugins } from '../plugins/index.ts';
import { loadAndConvertEnv } from '../utils/env.ts';
import { findMonorepoRoot } from '../utils/index.ts';
import { createApplicationCodeSplitting } from './code-split.ts';
import { getCommonConfig } from './common.ts';

function defineApplicationConfig(userConfigPromise?: DefineApplicationOptions) {
  return defineConfig(async (config) => {
    const options = await userConfigPromise?.(config);
    const { base, port, ...envConfig } = await loadAndConvertEnv();
    const { command, mode } = config;
    const { application = {}, vite = {} } = options || {};
    const root = process.cwd();
    const isBuild = command === 'build';
    const env = loadEnv(mode, root);

    const plugins = await loadApplicationPlugins({
      archiver: true,
      archiverPluginOptions: {},
      compress: false,
      compressTypes: ['brotli', 'gzip'],
      devtools: true,
      env,
      extraAppConfig: true,
      html: true,
      i18n: true,
      injectAppLoading: true,
      injectMetadata: true,
      isBuild,
      license: true,
      mode,
      print: !isBuild,
      printInfoMap: {
        'Gitee link': 'https://gitee.com/mudtools/RuoYiPlusNet',
      },
      vxeTableLazyImport: true,
      ...envConfig,
      ...application,
    });

    const { injectGlobalScss = true, codeSplittingProfile } = application;

    const applicationConfig: UserConfig = {
      base,
      build: {
        rolldownOptions: {
          output: {
            assetFileNames: '[ext]/[name]-[hash].[ext]',
            chunkFileNames: 'js/[name]-[hash].js',
            codeSplitting: createApplicationCodeSplitting(codeSplittingProfile),
            entryFileNames: 'jse/index-[name]-[hash].js',
            minify: isBuild
              ? {
                  compress: {
                    dropDebugger: true,
                  },
                }
              : false,
          },
        },
        // Tailwind v4 已将实际浏览器基线抬到 Chrome111/Safari16.4（依赖 color-mix/@property/@layer，
        // 无法 polyfill 降级），故 JS target 对齐现代基线，同时消除 BigInt 字面量(0n)无法降级的警告
        target: 'es2022',
      },
      css: createCssOptions(injectGlobalScss, root),
      plugins,
      server: {
        host: true,
        port,
        warmup: {
          // 预热文件
          clientFiles: [
            './index.html',
            './src/bootstrap.ts',
            './src/{views,layouts,router,stores,api,adapter}/*',
          ],
        },
      },
    };

    const mergedCommonConfig = mergeConfig(
      await getCommonConfig(),
      applicationConfig,
    );
    return mergeConfig(mergedCommonConfig, vite);
  });
}

function createCssOptions(
  injectGlobalScss = true,
  appRoot = process.cwd(),
): CSSOptions {
  const monorepoRoot = findMonorepoRoot();
  const appName = basename(appRoot);
  return {
    preprocessorOptions: injectGlobalScss
      ? {
          scss: {
            additionalData: (content: string, filepath: string) => {
              const relativePath = relative(monorepoRoot, filepath);
              if (
                relativePath.startsWith(`${appName}${path.sep}src${path.sep}`)
              ) {
                return `@use "${appName}/src/styles/global" as *;\n${content}`;
              }
              return content;
            },
            importers: [new NodePackageImporter()],
            loadPaths: [monorepoRoot],
          },
        }
      : {},
  };
}

export { defineApplicationConfig };
