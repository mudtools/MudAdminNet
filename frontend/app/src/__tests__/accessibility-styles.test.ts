import { describe, expect, it } from 'vitest';

import appIndexSource from '../../index.html?raw';
import errorStateSource from '../components/MudErrorState.vue?raw';
import themeSource from '../composables/use-theme.ts?raw';
import loginSource from '../views/auth/LoginView.vue?raw';
import homeSource from '../views/dashboard/HomeView.vue?raw';
import devicesSource from '../views/devices/DevicesView.vue?raw';
import messagesSource from '../views/messages/MessagesView.vue?raw';
import profileSource from '../views/profile/ProfileView.vue?raw';

describe('移动端无障碍样式', () => {
  it('错误状态与验证码点击区域使用 44px 共享触摸令牌', () => {
    expect(errorStateSource).toContain(
      'min-height: var(--mud-mobile-touch-target)',
    );
    expect(errorStateSource).not.toContain('min-height: 38px');
    expect(loginSource).toContain("t('pages.app.auth.captchaRefreshAria')");
    expect(loginSource).toContain('min-height: var(--mud-mobile-touch-target)');
    expect(loginSource).not.toContain('height: 36px;\n  cursor: pointer');
  });

  it('消息时间与设备说明不再使用 10px 字号', () => {
    // 页面改版后类名会变，这里按「不得出现 10px 及以下字号」断言（Vant 徽标等 11px 除外）。
    for (const view of [messagesSource, devicesSource]) {
      expect(view).not.toMatch(/font-size:\s*(?:[1-9]|10)px/);
    }
  });

  it('品牌色不写死 hex，我的页面仍用共享渐变终点令牌', () => {
    expect(profileSource).toContain('var(--mud-color-primary-gradient-end)');
    for (const view of [homeSource, profileSource]) {
      expect(view).not.toContain('#4e91ff');
    }
    // 方案 §5.3「主色克制」：首页改版后不再使用渐变 hero，大面积背景走中性色
    expect(homeSource).not.toContain('linear-gradient');
  });

  it('浏览器主题色由共享令牌在运行时设置', () => {
    expect(appIndexSource).not.toMatch(/theme-color[^>]*#[\\da-f]{3,8}/i);
    expect(themeSource).toContain(
      'querySelector(\'meta[name="theme-color"]\')',
    );
    expect(themeSource).toContain('brandTokens.primary');
  });

  it('视口允许用户缩放（WCAG 1.4.4）', () => {
    expect(appIndexSource).not.toContain('user-scalable=no');
    expect(appIndexSource).not.toContain('maximum-scale');
    expect(appIndexSource).toContain('viewport-fit=cover');
  });
});
