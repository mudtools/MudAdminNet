import type { Preferences } from '../types';

import { describe, expect, it } from 'vitest';

import { applyUiStyle } from '../preferences-dom';

describe('applyUiStyle', () => {
  it('把全局界面风格下发到 <html data-ui-style>', () => {
    document.documentElement.removeAttribute('data-ui-style');

    const preference = {
      theme: { uiStyle: 'plain' },
    } as Pick<Preferences, 'theme'>;
    applyUiStyle(preference);

    expect(document.documentElement.dataset.uiStyle).toBe('plain');
  });

  it('切换风格时同步覆盖为最新值', () => {
    const preference = {
      theme: { uiStyle: 'brisk' },
    } as Pick<Preferences, 'theme'>;
    applyUiStyle(preference);

    expect(document.documentElement.dataset.uiStyle).toBe('brisk');
  });
});
