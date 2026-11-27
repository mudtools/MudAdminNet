import { BIZ_NAMESPACE } from '@/config';
import { initPreferences } from '@/core/preferences';

import { overridesPreferences } from './preferences';

async function initApplication() {
  await initPreferences({
    namespace: BIZ_NAMESPACE,
    overrides: overridesPreferences,
  });

  const { bootstrap } = await import('./bootstrap');
  await bootstrap();
}

initApplication();
