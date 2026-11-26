import { updatePreferences, usePreferences } from '@/core/preferences';

export function useContentMaximize() {
  const { contentIsMaximize } = usePreferences();

  function toggleMaximize() {
    updatePreferences({
      header: { hidden: !contentIsMaximize.value },
      sidebar: { hidden: !contentIsMaximize.value },
    });
  }

  return { contentIsMaximize, toggleMaximize };
}
