import { describe, expect, it } from 'vitest';

import appIndexSource from '../../index.html?raw';
import errorStateSource from '../components/ErrorState.vue?raw';
import mainSource from '../main.ts?raw';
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
    expect(loginSource).toContain('aria-label="刷新登录验证码"');
    expect(loginSource).toContain('min-height: var(--mud-mobile-touch-target)');
    expect(loginSource).not.toContain('height: 36px;\n  cursor: pointer');
  });

  it('消息时间与设备说明不再使用 10px 字号', () => {
    expect(messagesSource).not.toMatch(/font-size:\s*10px/);
    expect(devicesSource).not.toMatch(/font-size:\s*10px/);
    expect(messagesSource).toMatch(
      /\.message-title time\s*\{[^}]*font-size:\s*12px/,
    );
    expect(devicesSource).toMatch(/\.device-os\s*\{[^}]*font-size:\s*12px/);
  });

  it('首页与我的页面共享主色渐变终点', () => {
    for (const view of [homeSource, profileSource]) {
      expect(view).toContain('var(--mud-color-primary-gradient-end)');
      expect(view).not.toContain('#4e91ff');
    }
  });

  it('浏览器主题色由共享令牌在运行时设置', () => {
    expect(appIndexSource).not.toMatch(/theme-color[^>]*#[\\da-f]{3,8}/i);
    expect(mainSource).toContain('querySelector(\'meta[name="theme-color"]\')');
    expect(mainSource).toContain('brandTokens.primary');
  });
});
