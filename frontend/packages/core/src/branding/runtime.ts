import { reactive } from 'vue';

import {
  ADMIN_APP_SUFFIX,
  BIZ_APP_SUFFIX,
  BRAND_NAME,
  MOBILE_APP_SUFFIX,
} from './constants.js';

/** 品牌名称的系统参数键（三端共用，前端以构建期默认值兜底）。 */
export const BRAND_NAME_CONFIG_KEY = 'sys.brand.name';
/** 平台类型副标题的系统参数键；留空时各端使用内置默认后缀。 */
export const BRAND_PLATFORM_CONFIG_KEY = 'sys.brand.platform';

export type BrandPlatform = 'admin' | 'app' | 'biz';

/** 按参数键读取配置值的取数器，失败应抛错、未配置返回空字符串或 null。 */
export type BrandConfigFetcher = (
  key: string,
) => Promise<null | string | undefined>;

const PLATFORM_SUFFIX: Record<BrandPlatform, string> = {
  admin: ADMIN_APP_SUFFIX,
  app: MOBILE_APP_SUFFIX,
  biz: BIZ_APP_SUFFIX,
};

/**
 * 品牌运行期状态：默认值来自构建期常量，登录后由 `loadBrandSettings` 覆盖。
 * 只保存「原始配置值」，平台后缀在读取时按端拼接，避免把三端不同的端类型固化成一个全局值。
 */
export const brandSettings = reactive({
  name: BRAND_NAME,
  platform: '',
});

export function getBrandTexts(platform: BrandPlatform): {
  name: string;
  subtitle: string;
} {
  return {
    name: brandSettings.name || BRAND_NAME,
    subtitle: brandSettings.platform || PLATFORM_SUFFIX[platform],
  };
}

async function fetchConfigValue(
  fetcher: BrandConfigFetcher,
  key: string,
): Promise<null | string | undefined> {
  try {
    return await fetcher(key);
  } catch {
    return undefined;
  }
}

/**
 * 读取品牌参数并写入运行期状态。
 * 取数失败（未登录/网络异常/参数缺失）时保持构建期默认值，保证首屏可用。
 */
export async function loadBrandSettings(
  fetcher: BrandConfigFetcher,
): Promise<void> {
  const [name, platform] = await Promise.all([
    fetchConfigValue(fetcher, BRAND_NAME_CONFIG_KEY),
    fetchConfigValue(fetcher, BRAND_PLATFORM_CONFIG_KEY),
  ]);
  if (name !== undefined) {
    brandSettings.name = (name ?? '').trim() || BRAND_NAME;
  }
  if (platform !== undefined) {
    brandSettings.platform = (platform ?? '').trim();
  }
}
