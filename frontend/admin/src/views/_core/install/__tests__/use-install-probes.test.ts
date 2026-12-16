import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useInstallProbes } from '../composables/use-install-probes';
import {
  createDefaultForms,
  PASSWORD_DIGITS,
  PASSWORD_LETTERS,
} from '../options';

const api = vi.hoisted(() => ({
  testInstallDatabaseApi: vi.fn(),
  testInstallRedisApi: vi.fn(),
  testInstallVectorApi: vi.fn(),
}));

vi.mock('@/api/install', () => ({
  testInstallDatabaseApi: (...args: unknown[]) =>
    api.testInstallDatabaseApi(...args),
  testInstallRedisApi: (...args: unknown[]) => api.testInstallRedisApi(...args),
  testInstallVectorApi: (...args: unknown[]) =>
    api.testInstallVectorApi(...args),
}));

const t = (key: string) => key;

function createProbes() {
  const forms = createDefaultForms(t);
  return { forms, probes: useInstallProbes(forms, t) };
}

describe('use-install-probes', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.restoreAllMocks();
    (window as any).message = {
      error: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    };
  });

  it('数据库测试成功时回写结果并提示成功文案', async () => {
    api.testInstallDatabaseApi.mockResolvedValue({
      message: '连接成功',
      success: true,
    });
    const { probes } = createProbes();

    await probes.testDatabase({} as any);

    expect(probes.databaseTest.value).toEqual({
      message: '连接成功',
      success: true,
    });
    expect(window.message.success).toHaveBeenCalledWith(
      'pages.core.install.database.successMessage',
    );
  });

  it('数据库测试失败结果与异常都落到失败卡片', async () => {
    api.testInstallDatabaseApi.mockResolvedValueOnce({
      message: '端口不可达',
      success: false,
    });
    const failed = createProbes();
    await failed.probes.testDatabase({} as any);
    expect(failed.probes.databaseTest.value?.success).toBe(false);
    expect(window.message.warning).toHaveBeenCalledWith('端口不可达');

    api.testInstallDatabaseApi.mockRejectedValueOnce(new Error('网络错误'));
    const errored = createProbes();
    await errored.probes.testDatabase({} as any);
    expect(errored.probes.databaseTest.value).toEqual({
      message: '网络错误',
      success: false,
    });
  });

  it('缓存与向量测试同样回写结果', async () => {
    api.testInstallRedisApi.mockResolvedValue({ message: 'ok', success: true });
    api.testInstallVectorApi.mockResolvedValue({
      extensionDetected: true,
      extensionVersion: '0.8.0',
      message: '已安装',
      provider: 'PgVector',
      success: true,
    });
    const { probes } = createProbes();

    await probes.testRedis({} as any);
    await probes.testVector({});

    expect(probes.redisTest.value?.success).toBe(true);
    expect(probes.vectorTest.value?.extensionDetected).toBe(true);
  });

  it('请求竞态：先发的过期响应不覆盖新结果', async () => {
    let resolveFirst: (value: unknown) => void = () => {};
    api.testInstallDatabaseApi
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce({ message: '最新结果', success: true });

    const { probes } = createProbes();
    const first = probes.testDatabase({} as any);
    const second = probes.testDatabase({} as any);

    resolveFirst({ message: '过期结果', success: false });
    await Promise.all([first, second]);

    expect(probes.databaseTest.value?.message).toBe('最新结果');
  });

  it('reset 让旧测试结果立即失效', async () => {
    api.testInstallRedisApi.mockResolvedValue({ message: 'ok', success: true });
    const { probes } = createProbes();
    await probes.testRedis({} as any);
    expect(probes.redisTest.value?.success).toBe(true);

    probes.reset('redis');
    expect(probes.redisTest.value).toBeUndefined();
  });

  it('管理员校验覆盖账号、昵称、口令强度与确认、邮箱', () => {
    const { forms, probes } = createProbes();
    const admin = forms.admin;

    admin.userName = '1abc';
    expect(probes.validateAdmin()).toBe(
      'pages.core.install.admin.validation.userName',
    );

    admin.userName = 'admin';
    admin.nickName = '';
    expect(probes.validateAdmin()).toBe(
      'pages.core.install.admin.validation.nickName',
    );

    admin.nickName = '管理员';
    admin.password = '12345678';
    admin.confirmPassword = '12345678';
    expect(probes.validateAdmin()).toBe(
      'pages.core.install.admin.validation.passwordComplexity',
    );

    admin.password = 'Abcdef12';
    admin.confirmPassword = 'Abcdef12';
    admin.email = 'bad-email';
    expect(probes.validateAdmin()).toBe(
      'pages.core.install.admin.validation.email',
    );

    admin.email = '';
    expect(probes.validateAdmin()).toBe('');
  });

  it('生成口令为 14 位且同时含字母与数字，并回填确认框', () => {
    vi.spyOn(crypto, 'getRandomValues').mockImplementation((array) => {
      (array as Uint8Array).fill(1);
      return array;
    });
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText: vi.fn().mockResolvedValue(undefined) },
    });
    const { forms, probes } = createProbes();

    probes.generatePassword();

    const password = forms.admin.password;
    expect(password).toHaveLength(14);
    expect(PASSWORD_LETTERS).toContain(password[0]);
    expect(PASSWORD_DIGITS).toContain(password.at(-1));
    expect(password.slice(1, -1)).toMatch(/^[A-Za-z0-9]{12}$/);
    expect(forms.admin.confirmPassword).toBe(password);
    expect(navigator.clipboard.writeText).toHaveBeenCalledWith(password);
  });
});
