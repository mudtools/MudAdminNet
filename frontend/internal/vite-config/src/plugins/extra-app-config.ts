import type { PluginOption } from 'vite';

import { loadEnv } from '../utils/env.ts';
import {
  colors,
  generatorContentHash,
  readPackageJSON,
} from '../utils/index.ts';

interface PluginOptions {
  isBuild: boolean;
  root: string;
}

const GLOBAL_CONFIG_FILE_NAME = '_app-config';
const VBEN_ADMIN_PRO_APP_CONF = '_VBEN_ADMIN_PRO_APP_CONF_';

/**
 * 允许进入浏览器运行时的全局配置白名单。
 * 只放公钥与公开开关：任何私钥/密钥一旦进入 window 等于公开资产。
 */
const ALLOWED_GLOBAL_KEYS = [
  'VITE_GLOB_API_URL',
  'VITE_GLOB_APP_CLIENT_ID',
  'VITE_GLOB_ENABLE_ENCRYPT',
  'VITE_GLOB_RSA_PUBLIC_KEY',
  'VITE_GLOB_SSE_ENABLE',
] as const;

/**
 * 用于将配置文件抽离出来并注入到项目中
 * @returns
 */

async function viteExtraAppConfigPlugin({
  isBuild,
  root,
}: PluginOptions): Promise<PluginOption | undefined> {
  let publicPath: string;
  let source: string;
  let hash: string;

  if (!isBuild) {
    return;
  }

  const { version = '' } = await readPackageJSON(root);

  return {
    async configResolved(config) {
      publicPath = ensureTrailingSlash(config.base);
      source = await getConfigSource();
      hash = generatorContentHash(source, 8);
    },
    async generateBundle() {
      try {
        this.emitFile({
          fileName: `${GLOBAL_CONFIG_FILE_NAME}-${version}-${hash}.js`,
          source,
          type: 'asset',
        });

        console.log(colors.cyan(`✨configuration file is build successfully!`));
      } catch (error) {
        console.log(
          colors.red(
            `configuration file configuration file failed to package:\n${error}`,
          ),
        );
      }
    },
    name: 'vite:extra-app-config',
    async transformIndexHtml(html) {
      const appConfigSrc = `${publicPath}${GLOBAL_CONFIG_FILE_NAME}-${version}-${hash}.js`;

      return {
        html,
        tags: [{ attrs: { src: appConfigSrc }, tag: 'script' }],
      };
    },
  };
}

async function getConfigSource() {
  const loaded = await loadEnv();
  const config = Object.fromEntries(
    ALLOWED_GLOBAL_KEYS.filter((key) => key in loaded).map((key) => [
      key,
      loaded[key],
    ]),
  );
  const windowVariable = `window.${VBEN_ADMIN_PRO_APP_CONF}`;
  // 确保变量不会被修改
  let source = `${windowVariable}=${JSON.stringify(config)};`;
  source += `
    Object.freeze(${windowVariable});
    Object.defineProperty(window, "${VBEN_ADMIN_PRO_APP_CONF}", {
      configurable: false,
      writable: false,
    });
  `.replaceAll(/\s/g, '');
  return source;
}

function ensureTrailingSlash(path: string) {
  return path.endsWith('/') ? path : `${path}/`;
}

export { viteExtraAppConfigPlugin };
