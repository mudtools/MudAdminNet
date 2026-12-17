import { showToast } from '@/adapters/mobile-ui';

/** 离线拦截：会发请求的动作统一先提示，避免「转圈后失败」 */
export function ensureOnline(network: { online: boolean }): boolean {
  if (network.online) {
    return true;
  }
  showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
  return false;
}
