import type { InstallApi as InstallApiNs } from '@/api/install';

import type { ComputedRef, Ref } from 'vue';
import type { Router } from 'vue-router';

import type { DatabaseProvider } from '../options';

import { computed, onBeforeUnmount, ref } from 'vue';

import {
  downloadInstallFile,
  getInstallStatusApi,
  precheckInstallApi,
  verifyInstallTokenApi,
} from '@/api/install';
import { invalidateInstallStatusCache } from '@/router/guard';
import { LOGIN_PATH } from '@mud/foundation';

export interface InstallStatusHooks {
  applyConnection?: (connection?: InstallApiNs.InstallConnection) => void;
  applyVectorProvider?: (provider?: InstallApiNs.VectorStoreProvider) => void;
  getDatabaseProvider?: () => DatabaseProvider;
  jumpToStep?: (step: number) => void;
}

export interface InstallStatus {
  connectionSource: Ref<'current' | 'manual'>;
  currentConfigAvailable: ComputedRef<boolean>;
  decoratePrecheck: (
    result: InstallApiNs.PrecheckResult,
  ) => InstallApiNs.PrecheckResult;
  download: (kind: 'logs' | 'report') => Promise<void>;
  downloading: Ref<boolean>;
  failed: ComputedRef<boolean>;
  fieldsLocked: ComputedRef<boolean>;
  goLogin: () => void;
  installed: ComputedRef<boolean>;
  installing: ComputedRef<boolean>;
  loadPrecheck: () => Promise<void>;
  loadStatus: (initial?: boolean) => Promise<void>;
  loading: Ref<boolean>;
  managed: ComputedRef<boolean>;
  pgVectorSupported: ComputedRef<boolean>;
  precheck: Ref<InstallApiNs.PrecheckResult | undefined>;
  replaceWith: (status: InstallApiNs.InstallStatus) => void;
  requiresRestart: ComputedRef<boolean>;
  startPolling: () => void;
  status: Ref<InstallApiNs.InstallStatus | undefined>;
  stopPolling: () => void;
  submitToken: () => Promise<void>;
  tokenChecking: Ref<boolean>;
  tokenGate: Ref<boolean>;
  tokenInput: Ref<string>;
  useCurrentConfig: ComputedRef<boolean>;
  vectorFieldsLocked: ComputedRef<boolean>;
}

const POLL_INTERVAL = 2000;

/** 安装状态、轮询、预检与令牌：只关心服务端状态与生命周期，不持有表单 */
export function useInstallStatus(
  hooks: InstallStatusHooks,
  router: Router,
  t: (key: string, args?: Record<string, unknown>) => string,
): InstallStatus {
  const status = ref<InstallApiNs.InstallStatus>();
  const precheck = ref<InstallApiNs.PrecheckResult>();
  const loading = ref(true);
  const downloading = ref(false);
  const tokenGate = ref(false);
  const tokenInput = ref('');
  const tokenChecking = ref(false);
  // 连接配置来源：部署配置（appsettings.json / 环境变量）或向导手工填写
  const connectionSource = ref<'current' | 'manual'>('manual');

  let pollTimer: number | undefined;

  const managed = computed(() => status.value?.mode === 'managed');
  const installed = computed(() => status.value?.status === 'installed');
  const failed = computed(() => status.value?.status === 'failed');
  const installing = computed(() => status.value?.status === 'installing');
  const requiresRestart = computed(
    () => status.value?.requiresRestart === true,
  );
  const currentConfigAvailable = computed(
    () => status.value?.currentConfigAvailable === true,
  );
  // 使用部署配置中的已有连接（无需重填密码，尤其适合运维手工配置连接串的场景）
  const useCurrentConfig = computed(
    () =>
      !managed.value &&
      currentConfigAvailable.value &&
      connectionSource.value === 'current',
  );
  // 连接字段只读：托管部署或直接复用部署配置
  const fieldsLocked = computed(() => managed.value || useCurrentConfig.value);
  // 向量存储同样只在单机手工填写时可改
  const vectorFieldsLocked = computed(
    () => managed.value || useCurrentConfig.value,
  );
  // 主库非 PostgreSQL 时 PgVector 不可用
  const pgVectorSupported = computed(
    () => hooks.getDatabaseProvider?.() === 'postgresql',
  );

  function stopPolling() {
    if (pollTimer) {
      window.clearInterval(pollTimer);
      pollTimer = undefined;
    }
  }

  function startPolling() {
    stopPolling();
    pollTimer = window.setInterval(async () => {
      await loadStatus();
      if (status.value?.status !== 'installing') {
        stopPolling();
      }
    }, POLL_INTERVAL);
  }

  async function loadStatus(initial = false) {
    try {
      status.value = await getInstallStatusApi();
      // 部署配置中已有连接时默认直接复用，避免重新输入密码；手工模式下不做覆盖
      if (
        status.value.currentConfigAvailable &&
        !managed.value &&
        (initial || connectionSource.value === 'current')
      ) {
        connectionSource.value = 'current';
      }
      if (initial || fieldsLocked.value) {
        hooks.applyConnection?.(status.value.currentConfig);
        // 锁定态下向量存储以部署配置为准，避免单单选框停留在向导默认值
        if (vectorFieldsLocked.value && status.value.vectorStoreProvider) {
          hooks.applyVectorProvider?.(status.value.vectorStoreProvider);
        }
      }
      if (status.value.status === 'installed') {
        stopPolling();
      } else if (status.value.status === 'installing') {
        hooks.jumpToStep?.(4);
        startPolling();
      } else if (status.value.status === 'failed') {
        // 密码不会落盘，刷新后重试需要重新填写连接信息与管理员密码
        hooks.jumpToStep?.(initial ? 0 : 4);
      }

      if (status.value.tokenRequired && !status.value.tokenVerified) {
        tokenGate.value = true;
      }
    } catch {
      // 后端不可达时保持当前页面，用户可重新加载重试
    } finally {
      loading.value = false;
    }
  }

  /** 追加浏览器与服务器时间偏差提示（仅警告，不阻断） */
  function decoratePrecheck(
    result: InstallApiNs.PrecheckResult,
  ): InstallApiNs.PrecheckResult {
    const items = [...result.items];
    const serverTime = Date.parse(result.serverTime);
    if (!Number.isNaN(serverTime)) {
      const diffMinutes = Math.abs(serverTime - Date.now()) / 60_000;
      const skewed = diffMinutes > 5;
      items.push({
        key: 'clock-sync',
        level: skewed ? 'warn' : 'pass',
        message: skewed
          ? t('pages.core.install.execute.clockSkew', {
              minutes: Math.round(diffMinutes),
            })
          : t('pages.core.install.execute.clockOk'),
        name: t('pages.core.install.execute.clockSync'),
      });
    }
    return { ...result, items };
  }

  async function loadPrecheck() {
    try {
      const result = await precheckInstallApi();
      precheck.value = decoratePrecheck(result);
    } catch {
      precheck.value = undefined;
    }
  }

  async function submitToken() {
    const token = tokenInput.value.trim();
    if (!token) {
      window.message.warning(t('pages.core.install.token.empty'));
      return;
    }

    tokenChecking.value = true;
    try {
      await verifyInstallTokenApi(token);
      tokenGate.value = false;
      window.message.success(t('pages.core.install.token.success'));
      await Promise.all([loadStatus(), loadPrecheck()]);
    } catch (error: any) {
      window.message.error(
        error?.message || t('pages.core.install.token.error'),
      );
    } finally {
      tokenChecking.value = false;
    }
  }

  async function download(kind: 'logs' | 'report') {
    downloading.value = true;
    try {
      await downloadInstallFile(kind);
    } catch (error: any) {
      window.message.error(
        error?.message || t('pages.core.install.actions.downloadFailed'),
      );
    } finally {
      downloading.value = false;
    }
  }

  function replaceWith(next: InstallApiNs.InstallStatus) {
    status.value = next;
  }

  function goLogin() {
    // 安装已完成，清空路由守卫里的安装状态缓存，避免旧状态把用户送回向导
    invalidateInstallStatusCache();
    router.replace(LOGIN_PATH);
  }

  onBeforeUnmount(stopPolling);

  return {
    connectionSource,
    currentConfigAvailable,
    decoratePrecheck,
    download,
    downloading,
    failed,
    fieldsLocked,
    goLogin,
    installed,
    installing,
    loadPrecheck,
    loadStatus,
    loading,
    managed,
    pgVectorSupported,
    precheck,
    replaceWith,
    requiresRestart,
    startPolling,
    status,
    stopPolling,
    submitToken,
    tokenChecking,
    tokenGate,
    tokenInput,
    useCurrentConfig,
    vectorFieldsLocked,
  };
}
