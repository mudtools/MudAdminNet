declare const BRAND_NAME: 'MudAdmin.net';
declare const ADMIN_APP_SUFFIX: '平台管理端';
declare const BIZ_APP_SUFFIX: '业务平台端';
declare const MOBILE_APP_SUFFIX: 'APP端';
declare const ADMIN_APP_NAME: 'MudAdmin.net 平台管理端';
declare const BIZ_APP_NAME: 'MudAdmin.net 业务平台端';
declare const MOBILE_APP_NAME: 'MudAdmin.net APP端';
declare const BRAND_LOGO_URL: string;

declare const BRAND_NAME_CONFIG_KEY: 'sys.brand.name';
declare const BRAND_PLATFORM_CONFIG_KEY: 'sys.brand.platform';

type BrandPlatform = 'admin' | 'app' | 'biz';
type BrandConfigFetcher = (key: string) => Promise<null | string | undefined>;
type BrandTextLocalizer = (key: string) => string;

declare const brandSettings: { name: string; platform: string };

declare function getBrandTexts(
  platform: BrandPlatform,
  localize?: BrandTextLocalizer,
): {
  name: string;
  subtitle: string;
};

declare function loadBrandSettings(fetcher: BrandConfigFetcher): Promise<void>;

export {
  ADMIN_APP_NAME,
  ADMIN_APP_SUFFIX,
  BIZ_APP_NAME,
  BIZ_APP_SUFFIX,
  BRAND_LOGO_URL,
  BRAND_NAME,
  BRAND_NAME_CONFIG_KEY,
  BRAND_PLATFORM_CONFIG_KEY,
  brandSettings,
  getBrandTexts,
  loadBrandSettings,
  MOBILE_APP_NAME,
  MOBILE_APP_SUFFIX,
};
export type { BrandConfigFetcher, BrandPlatform, BrandTextLocalizer };
