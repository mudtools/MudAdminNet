import { BIZ_NAMESPACE } from '@/config';
import { initPreferences } from '@/core/preferences';
import { unmountGlobalLoading } from '@mud/foundation';
import { brandTokens } from '@mud/styles/theme';

import { overridesPreferences } from './preferences';

document
  .querySelector('meta[name="theme-color"]')
  ?.setAttribute('content', brandTokens.surface);

async function initApplication() {
  await initPreferences({
    namespace: BIZ_NAMESPACE,
    overrides: overridesPreferences,
  });

  const { bootstrap } = await import('./bootstrap');
  await bootstrap();

  // 移除并销毁首屏 loading（由 Vite 的 injectAppLoading 注入）
  unmountGlobalLoading();
}

initApplication();
