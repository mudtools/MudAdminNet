import type { Preferences } from './types';

import { isMacOs } from '@mud/foundation';

/** 应用色弱/灰色模式到根元素类名。 */
export function applyColorMode(preference: Pick<Preferences, 'app'>) {
  if (typeof document === 'undefined') {
    return;
  }
  const { colorGrayMode, colorWeakMode } = preference.app;
  const dom = document.documentElement;
  dom.classList.toggle('invert-mode', colorWeakMode);
  dom.classList.toggle('grayscale-mode', colorGrayMode);
}

/** 初始化平台标识（macOs / window），供快捷键提示等样式使用。 */
export function applyPlatformDataset() {
  if (typeof document === 'undefined') {
    return;
  }
  document.documentElement.dataset.platform = isMacOs() ? 'macOs' : 'window';
}
