import type { InstallProbes } from '../composables/use-install-probes';
import type { InstallStatus } from '../composables/use-install-status';

import { reactive, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useInstallWizard } from '../composables/use-install-wizard';
import { createDefaultForms } from '../options';

const api = vi.hoisted(() => ({ executeInstallApi: vi.fn() }));

vi.mock('@/api/install', () => ({
  executeInstallApi: (...args: unknown[]) => api.executeInstallApi(...args),
}));

const t = (key: string) => key;

function createWizard(
  overrides: {
    fieldsLocked?: boolean;
    pgVectorSupported?: boolean;
    vectorFieldsLocked?: boolean;
  } = {},
) {
  const forms = reactive(createDefaultForms(t));
  const adminValidation = ref('');
  const fieldsLocked = ref(overrides.fieldsLocked ?? false);
  const vectorFieldsLocked = ref(overrides.vectorFieldsLocked ?? false);
  const pgVectorSupported = ref(overrides.pgVectorSupported ?? true);
  const statusValue = ref<any>();
  const startPolling = vi.fn();
  const replaceWith = vi.fn();

  const status = {
    fieldsLocked,
    pgVectorSupported,
    replaceWith,
    startPolling,
    status: statusValue,
    vectorFieldsLocked,
  } as unknown as InstallStatus;

  const probes = {
    databaseTest: ref<any>(),
    redisTest: ref<any>(),
    reset: vi.fn(),
    validateAdmin: vi.fn(() => adminValidation.value),
    vectorTest: ref<any>(),
  } as unknown as InstallProbes;

  const wizard = useInstallWizard(forms, status, probes, t);
  return { adminValidation, forms, probes, status, wizard };
}

describe('use-install-wizard', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    (window as any).message = {
      error: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    };
  });

  it('切换数据库类型同步默认端口与库名，用户改过的库名不回退', async () => {
    const { forms, wizard } = createWizard();
    expect(wizard.stepTitles.value).toHaveLength(5);
    expect(wizard.progressPercent.value).toBe(20);

    forms.database.database = 'custom-db';
    forms.database.provider = 'postgresql';
    await Promise.resolve();

    expect(forms.database.port).toBe('5432');
    expect(forms.database.database).toBe('custom-db');

    forms.database.database = 'mud-admin-plus';
    forms.database.provider = 'mysql';
    await Promise.resolve();
    expect(forms.database.port).toBe('3306');
    expect(forms.database.autoCreateDatabase).toBe(true);

    forms.database.provider = 'oracle';
    await Promise.resolve();
    expect(forms.database.port).toBe('1521');
    expect(forms.database.autoCreateDatabase).toBe(false);
    expect(forms.database.database).toBe('MUD_ADMIN_PLUS');
  });

  it('payload：SQLite 走文件路径，端口缺省回退到提供方默认值', () => {
    const { forms, wizard } = createWizard();

    forms.database.provider = 'sqlite';
    forms.database.sqlitePath = ' /data/mud.db ';
    expect(wizard.buildDatabasePayload()).toEqual({
      autoCreateDatabase: true,
      database: '/data/mud.db',
      host: '',
      password: '',
      port: 0,
      provider: 'sqlite',
      userName: '',
    });

    forms.database.provider = 'mysql';
    forms.database.port = '';
    expect(wizard.buildDatabasePayload().port).toBe(3306);
  });

  it('payload：向量存储按选中提供程序裁剪字段', () => {
    const { forms, wizard } = createWizard();
    forms.vectorStore.provider = 'PgVector';
    forms.vectorStore.pgVectorConnectionString = ' pg://x ';
    forms.vectorStore.qdrantEndpoint = ' https://qd ';
    expect(wizard.buildVectorPayload()).toEqual({
      pgVectorConnectionString: 'pg://x',
      provider: 'PgVector',
      qdrantApiKey: undefined,
      qdrantEndpoint: '',
    });

    forms.vectorStore.provider = 'Qdrant';
    forms.vectorStore.qdrantEndpoint = 'https://qd';
    forms.vectorStore.qdrantApiKey = '';
    expect(wizard.buildVectorPayload().qdrantApiKey).toBeUndefined();
  });

  it('canNext：数据库需测试通过、PgVector 需实测、管理员需校验通过', async () => {
    const { adminValidation, forms, probes, wizard } = createWizard();
    expect(wizard.canNext.value).toBe(false);

    (probes.databaseTest as any).value = { success: true };
    expect(wizard.canNext.value).toBe(true);

    wizard.goTo(1);
    forms.vectorStore.provider = 'PgVector';
    expect(wizard.canNext.value).toBe(false);
    (probes.vectorTest as any).value = { success: true };
    expect(wizard.canNext.value).toBe(true);

    wizard.goTo(2);
    expect(wizard.canNext.value).toBe(false);
    (probes.redisTest as any).value = { success: true };
    expect(wizard.canNext.value).toBe(true);

    wizard.goTo(3);
    expect(wizard.canNext.value).toBe(true);
    adminValidation.value = '错误';
    expect(wizard.adminError.value).toBe('错误');
    expect(wizard.canNext.value).toBe(false);

    wizard.goTo(4);
    expect(wizard.canNext.value).toBe(true);
  });

  it('锁定时直接放行且摘要取部署配置', async () => {
    const { status, wizard } = createWizard({ fieldsLocked: true });
    (status.status as any).value = {
      currentConfig: {
        databaseHost: 'db',
        databaseName: 'mud',
        databasePort: 5432,
        databaseProvider: 'postgresql',
        redisHost: 'redis',
        redisPort: 6380,
      },
    };

    expect(wizard.canNext.value).toBe(true);
    expect(wizard.databaseSummary.value).toContain('PostgreSQL db:5432/mud');
    expect(wizard.effectiveVectorProvider.value).toBe('BuiltIn');
  });

  it('goTo：返回管理员步骤前清空密码，离开执行步重置确认', () => {
    const { forms, wizard } = createWizard();
    forms.admin.password = 'Abcdef12';
    forms.admin.confirmPassword = 'Abcdef12';
    wizard.confirmed.value = true;

    wizard.goTo(2);
    expect(forms.admin.password).toBe('');
    expect(forms.admin.confirmPassword).toBe('');

    wizard.confirmed.value = true;
    wizard.goTo(3);
    expect(wizard.confirmed.value).toBe(false);
  });

  it('开始安装：未确认与校验失败分别阻断', async () => {
    const { adminValidation, wizard } = createWizard();
    await wizard.startInstall();
    expect(window.message.warning).toHaveBeenCalledWith(
      'pages.core.install.actions.confirmRequired',
    );
    expect(api.executeInstallApi).not.toHaveBeenCalled();

    wizard.confirmed.value = true;
    adminValidation.value = '账号不合法';
    await wizard.startInstall();
    expect(wizard.step.value).toBe(3);
    expect(api.executeInstallApi).not.toHaveBeenCalled();
  });

  it('开始安装：提交 payload 并切换到执行步与轮询', async () => {
    const { forms, wizard } = createWizard();
    forms.admin.userName = 'admin';
    forms.admin.nickName = '管理员';
    forms.admin.password = 'Abcdef12';
    forms.admin.confirmPassword = 'Abcdef12';
    wizard.confirmed.value = true;

    api.executeInstallApi.mockResolvedValue({ status: 'installing' });
    await wizard.startInstall();

    expect(api.executeInstallApi).toHaveBeenCalledWith(
      expect.objectContaining({
        confirm: true,
        demoData: false,
        useCurrentConfig: false,
      }),
    );
    expect(wizard.step.value).toBe(4);
    expect(wizard.executing.value).toBe(false);
  });

  it('开始安装：锁定态使用部署配置且不提交向量与连接字段', async () => {
    const { forms, wizard } = createWizard({
      fieldsLocked: true,
      vectorFieldsLocked: true,
    });
    forms.admin.userName = 'admin';
    forms.admin.nickName = '管理员';
    forms.admin.password = 'Abcdef12';
    forms.admin.confirmPassword = 'Abcdef12';
    wizard.confirmed.value = true;

    api.executeInstallApi.mockResolvedValue({ status: 'installing' });
    await wizard.startInstall();

    const payload = api.executeInstallApi.mock.calls[0]?.[0] as any;
    expect(payload.useCurrentConfig).toBe(true);
    expect(payload.vectorStore).toBeUndefined();
    expect(payload.database.provider).toBe('mysql');
  });
});
