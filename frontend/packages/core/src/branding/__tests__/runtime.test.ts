import { describe, expect, it } from 'vitest';

import { brandSettings, getBrandTexts, loadBrandSettings } from '../runtime';

function resetBrand() {
  brandSettings.name = 'MudAdmin.net';
  brandSettings.platform = '';
}

describe('品牌运行期读取', () => {
  it('参数为空时使用各端构建期默认后缀', async () => {
    resetBrand();
    await loadBrandSettings(async () => '');

    expect(getBrandTexts('admin')).toEqual({
      name: 'MudAdmin.net',
      subtitle: '平台管理端',
    });
    expect(getBrandTexts('biz').subtitle).toBe('业务平台端');
    expect(getBrandTexts('app').subtitle).toBe('APP端');
  });

  it('读取系统参数后覆盖品牌名与平台类型', async () => {
    resetBrand();
    await loadBrandSettings(async (key) =>
      key === 'sys.brand.name' ? 'Acme' : '运营平台',
    );

    expect(getBrandTexts('admin')).toEqual({
      name: 'Acme',
      subtitle: '运营平台',
    });
  });

  it('取数失败时保持默认值', async () => {
    resetBrand();
    await loadBrandSettings(async () => {
      throw new Error('network');
    });

    expect(getBrandTexts('biz')).toEqual({
      name: 'MudAdmin.net',
      subtitle: '业务平台端',
    });
  });
});
