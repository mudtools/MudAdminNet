import { useAppName } from '@/composables/use-app-name';
import { brandSettings } from '@mud/core/branding';
import { afterEach, describe, expect, it } from 'vitest';

describe('移动端应用名称', () => {
  afterEach(() => {
    brandSettings.name = 'MudAdmin.net';
    brandSettings.platform = '';
  });

  it('默认使用构建期品牌名与端类型后缀', () => {
    expect(useAppName().value).toBe('MudAdmin.net APP端');
  });

  it('系统参数覆盖名称与副标题后立即生效', () => {
    const appName = useAppName();

    brandSettings.name = 'Acme';
    brandSettings.platform = '运营平台';

    expect(appName.value).toBe('Acme 运营平台');
  });

  it('副标题留空时回退到端类型后缀', () => {
    brandSettings.name = 'Acme';
    brandSettings.platform = '';

    expect(useAppName().value).toBe('Acme APP端');
  });
});
