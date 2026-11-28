import { useAppConfig } from '@/hooks/use-app-config';
import { resolveStorageUrl } from '@mud/foundation';

const appConfig = useAppConfig(import.meta.env, import.meta.env.PROD);

/**
 * 把后端返回的存储地址（如 `/upload/2026/01/01/xxx.png`）解析为当前应用可访问的地址。
 * 本地 OSS 只返回站点绝对路径，不补 API 前缀会打到前端站点导致 404。
 */
export function resolveAssetUrl(url?: null | string): string {
  return resolveStorageUrl(url, appConfig.apiURL);
}
