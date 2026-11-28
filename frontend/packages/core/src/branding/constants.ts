const BRAND_NAME = 'MudAdmin.net';
const ADMIN_APP_SUFFIX = '平台管理端';
const BIZ_APP_SUFFIX = '业务平台端';
const MOBILE_APP_SUFFIX = 'APP端';
const ADMIN_APP_NAME = `${BRAND_NAME} ${ADMIN_APP_SUFFIX}`;
const BIZ_APP_NAME = `${BRAND_NAME} ${BIZ_APP_SUFFIX}`;
const MOBILE_APP_NAME = `${BRAND_NAME} ${MOBILE_APP_SUFFIX}`;
const BRAND_LOGO_URL = new URL('./assets/mud.svg', import.meta.url).href;

export {
  ADMIN_APP_NAME,
  ADMIN_APP_SUFFIX,
  BIZ_APP_NAME,
  BIZ_APP_SUFFIX,
  BRAND_LOGO_URL,
  BRAND_NAME,
  MOBILE_APP_NAME,
  MOBILE_APP_SUFFIX,
};
