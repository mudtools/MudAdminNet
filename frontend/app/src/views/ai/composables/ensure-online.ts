import { showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

/** 离线拦截：会发请求的动作统一先提示，避免「转圈后失败」 */
export function ensureOnline(network: { online: boolean }): boolean {
  if (network.online) {
    return true;
  }
  showToast({
    message: t('pages.app.common.networkOfflineBanner'),
    type: 'fail',
  });
  return false;
}
