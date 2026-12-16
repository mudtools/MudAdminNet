import type { InstallApi as InstallApiNs } from '@/api/install';

import type { ComputedRef, Ref } from 'vue';

import type { DatabaseProvider, InstallForms } from '../options';
import type { InstallProbes } from './use-install-probes';
import type { InstallStatus } from './use-install-status';

import { computed, ref, watch } from 'vue';

import { executeInstallApi } from '@/api/install';

import {
  applyConnectionToForms,
  applyDatabaseProvider,
  DATABASE_PROVIDER_LABELS,
  DATABASE_PROVIDER_PORTS,
  VECTOR_PROVIDER_DESCRIPTION_KEYS,
  VECTOR_PROVIDER_LABELS,
} from '../options';
import { useInstallStepOptions } from './use-install-step-options';

type Translate = (key: string, args?: Record<string, unknown>) => string;

export interface InstallWizard {
  activeStepHint: ComputedRef<string>;
  activeVectorDescription: ComputedRef<string>;
  adminError: ComputedRef<string>;
  applyConnection: (connection?: InstallApiNs.InstallConnection) => void;
  applyVectorProvider: (provider?: InstallApiNs.VectorStoreProvider) => void;
  canNext: ComputedRef<boolean>;
  confirmed: Ref<boolean>;
  connectionSourceOptions: ComputedRef<
    { label: string; value: 'current' | 'manual' }[]
  >;
  databaseSummary: ComputedRef<string>;
  demoData: Ref<boolean>;
  executing: Ref<boolean>;
  goTo: (target: number) => void;
  providerOptions: ComputedRef<{ label: string; value: DatabaseProvider }[]>;
  step: Ref<number>;
  stepDescriptions: ComputedRef<string[]>;
  stepNames: ComputedRef<string[]>;
  stepTitles: ComputedRef<string[]>;
  stepCount: number;
  progressPercent: ComputedRef<number>;
  startInstall: () => Promise<void>;
  effectiveVectorProvider: ComputedRef<InstallApiNs.VectorStoreProvider>;
  vectorExtensionBadge: ComputedRef<{
    text: string;
    tone: 'fail' | 'ok' | 'unknown';
  }>;
  vectorProviderOptions: ComputedRef<
    {
      disabled: boolean;
      label: string;
      value: InstallApiNs.VectorStoreProvider;
    }[]
  >;
  vectorSummary: ComputedRef<string>;
  buildDatabasePayload: () => InstallApiNs.DatabaseConfig;
  buildRedisPayload: () => InstallApiNs.RedisConfig;
  buildVectorPayload: () => InstallApiNs.VectorStoreConfig;
}

/** 表单模型、步骤导航、校验与安装提交：不持有 status 请求与轮询 */
export function useInstallWizard(
  forms: InstallForms,
  status: InstallStatus,
  probes: InstallProbes,
  t: Translate,
): InstallWizard {
  const step = ref(0);
  const confirmed = ref(false);
  // 演示数据默认不写入：生产安装不应带已知口令的演示账号与示例业务数据，装完可在「模块数据」补装
  const demoData = ref(false);
  const executing = ref(false);
  const stepOptions = useInstallStepOptions(t, step, status.pgVectorSupported);

  // 连接参数一旦变化，之前的测试结果立即失效，避免用旧结果继续下一步
  watch(
    () => forms.database,
    () => probes.reset('database'),
    { deep: true },
  );
  watch(
    () => forms.redis,
    () => probes.reset('redis'),
    { deep: true },
  );
  watch(
    () => forms.vectorStore,
    () => probes.reset('vector'),
    { deep: true },
  );

  // 切换数据库类型时同步默认端口；Oracle 必须提前建库，不允许自动创建
  watch(
    () => forms.database.provider,
    (provider, previous) => {
      applyDatabaseProvider(forms.database, provider, previous);
    },
    { flush: 'sync' },
  );

  const databaseSummary = computed(() => {
    if (status.fieldsLocked.value) {
      const connection = status.status.value?.currentConfig;
      const provider = (connection?.databaseProvider ||
        'mysql') as DatabaseProvider;
      return provider === 'sqlite'
        ? `SQLite ${connection?.databaseName ?? ''}`
        : `${DATABASE_PROVIDER_LABELS[provider]} ${
            connection?.databaseHost ?? ''
          }:${connection?.databasePort ?? ''}/${connection?.databaseName ?? ''}`;
    }
    return forms.database.provider === 'sqlite'
      ? `SQLite ${forms.database.sqlitePath}`
      : `${DATABASE_PROVIDER_LABELS[forms.database.provider]} ${
          forms.database.host
        }:${forms.database.port}/${forms.database.database}`;
  });

  const adminError = computed(() => probes.validateAdmin());

  function buildDatabasePayload(): InstallApiNs.DatabaseConfig {
    if (forms.database.provider === 'sqlite') {
      return {
        provider: 'sqlite',
        host: '',
        port: 0,
        database: forms.database.sqlitePath.trim(),
        userName: '',
        password: '',
        autoCreateDatabase: forms.database.autoCreateDatabase,
      };
    }
    return {
      provider: forms.database.provider,
      host: forms.database.host,
      port:
        Number(forms.database.port) ||
        DATABASE_PROVIDER_PORTS[forms.database.provider],
      database: forms.database.database,
      userName: forms.database.userName,
      password: forms.database.password,
      autoCreateDatabase: forms.database.autoCreateDatabase,
    };
  }

  function buildRedisPayload(): InstallApiNs.RedisConfig {
    return {
      ...forms.redis,
      port: Number(forms.redis.port) || 6379,
      database: Number(forms.redis.database) || 0,
    };
  }

  /** 未选中提供程序的字段不提交，避免把无关输入写进部署配置 */
  function buildVectorPayload(): InstallApiNs.VectorStoreConfig {
    const provider = forms.vectorStore.provider;
    return {
      provider,
      pgVectorConnectionString:
        provider === 'PgVector'
          ? forms.vectorStore.pgVectorConnectionString.trim()
          : '',
      qdrantEndpoint:
        provider === 'Qdrant' ? forms.vectorStore.qdrantEndpoint.trim() : '',
      qdrantApiKey:
        provider === 'Qdrant'
          ? forms.vectorStore.qdrantApiKey.trim() || undefined
          : undefined,
    };
  }

  const effectiveVectorProvider = computed<InstallApiNs.VectorStoreProvider>(
    () => {
      if (status.vectorFieldsLocked.value) {
        return (
          (status.status.value?.vectorStoreProvider as
            InstallApiNs.VectorStoreProvider | undefined) || 'BuiltIn'
        );
      }
      return forms.vectorStore.provider;
    },
  );
  const activeVectorDescription = computed(() =>
    t(VECTOR_PROVIDER_DESCRIPTION_KEYS[effectiveVectorProvider.value]),
  );
  const vectorSummary = computed(
    () => `${VECTOR_PROVIDER_LABELS[effectiveVectorProvider.value]}`,
  );
  // PgVector 扩展状态徽标：未检测 / 未安装 / 已安装（含版本）
  const vectorExtensionBadge = computed<{
    text: string;
    tone: 'fail' | 'ok' | 'unknown';
  }>(() => {
    const result = probes.vectorTest.value;
    if (!result) {
      return {
        tone: 'unknown',
        text: t('pages.core.install.vector.extensionNotTested'),
      };
    }
    if (result.extensionDetected) {
      return {
        tone: 'ok',
        text: t('pages.core.install.vector.extensionDetected', {
          version: result.extensionVersion ?? '-',
        }),
      };
    }
    return {
      tone: 'fail',
      text: t('pages.core.install.vector.extensionMissing'),
    };
  });

  const canNext = computed(() => {
    if (step.value === 0) {
      return (
        status.fieldsLocked.value || probes.databaseTest.value?.success === true
      );
    }
    if (step.value === 1) {
      // PgVector 必须实测通过（目标库扩展可读）；Qdrant 属可选增强，不强制
      return (
        status.vectorFieldsLocked.value ||
        (forms.vectorStore.provider === 'PgVector'
          ? probes.vectorTest.value?.success === true
          : true)
      );
    }
    if (step.value === 2) {
      return (
        status.fieldsLocked.value || probes.redisTest.value?.success === true
      );
    }
    if (step.value === 3) {
      return !adminError.value;
    }
    return true;
  });

  function applyConnection(connection?: InstallApiNs.InstallConnection) {
    applyConnectionToForms(forms, connection);
  }

  function applyVectorProvider(provider?: InstallApiNs.VectorStoreProvider) {
    if (provider) {
      forms.vectorStore.provider = provider;
    }
  }

  function goTo(target: number) {
    if (target === step.value) {
      return;
    }
    // 返回管理员步骤之前时清空密码，避免长时间驻留
    if (target < 3) {
      forms.admin.password = '';
      forms.admin.confirmPassword = '';
    }
    // 离开执行步骤后需要重新确认配置
    if (target !== 4) {
      confirmed.value = false;
    }
    step.value = target;
  }

  async function startInstall() {
    if (!confirmed.value) {
      window.message.warning(t('pages.core.install.actions.confirmRequired'));
      return;
    }
    const error = probes.validateAdmin();
    if (error) {
      window.message.warning(error);
      step.value = 3;
      return;
    }

    executing.value = true;
    try {
      const result = await executeInstallApi({
        database: buildDatabasePayload(),
        redis: buildRedisPayload(),
        // 复用部署配置时向量存储同样以 appsettings / 环境变量为准
        vectorStore: status.vectorFieldsLocked.value
          ? undefined
          : buildVectorPayload(),
        admin: {
          userName: forms.admin.userName,
          nickName: forms.admin.nickName,
          password: forms.admin.password,
          email: forms.admin.email || undefined,
        },
        confirm: true,
        // 复用部署配置时服务端直接读取 appsettings.json / 环境变量中的连接串
        useCurrentConfig: status.fieldsLocked.value,
        demoData: demoData.value,
      });
      status.replaceWith(result);
      step.value = 4;
      status.startPolling();
    } catch (error: any) {
      window.message.error(
        error?.message || t('pages.core.install.actions.startFailed'),
      );
    } finally {
      executing.value = false;
    }
  }

  return {
    ...stepOptions,
    activeVectorDescription,
    adminError,
    applyConnection,
    applyVectorProvider,
    buildDatabasePayload,
    buildRedisPayload,
    buildVectorPayload,
    canNext,
    confirmed,
    databaseSummary,
    demoData,
    executing,
    goTo,
    startInstall,
    step,
    effectiveVectorProvider,
    vectorExtensionBadge,
    vectorSummary,
  };
}
