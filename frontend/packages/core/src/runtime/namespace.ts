/**
 * 三端统一的存储/缓存命名空间口径：`${base}-${version}-${env}`。
 *
 * - base 由各端 `VITE_APP_NAMESPACE` 提供（app 用 `mud-app`）；
 * - version 取应用版本，升级后自动隔离旧键；
 * - env 为 `prod` / `test` / `dev`，环境之间互不污染。
 */
export function createAppNamespace(
  base: string,
  version: string,
  env: string,
): string {
  return `${base}-${version}-${env}`;
}

/** 由 Vite 环境推导环境后缀（与三端既有约定一致） */
export function resolveAppEnvironment(
  isProd: boolean,
  mode: string,
): 'dev' | 'prod' | 'test' {
  if (isProd) return 'prod';
  return mode === 'test' ? 'test' : 'dev';
}
