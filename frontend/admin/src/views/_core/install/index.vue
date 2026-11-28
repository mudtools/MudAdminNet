<script lang="ts" setup>
import type { InstallApi as InstallApiNs } from '@/api/install';

import {
  computed,
  onBeforeUnmount,
  onMounted,
  reactive,
  ref,
  watch,
} from 'vue';
import { useRouter } from 'vue-router';

import {
  downloadInstallFile,
  executeInstallApi,
  getInstallStatusApi,
  precheckInstallApi,
  testInstallDatabaseApi,
  testInstallRedisApi,
  verifyInstallTokenApi,
} from '@/api/install';
import { invalidateInstallStatusCache } from '@/router/guard';
import { BRAND_NAME } from '@mud/core/branding';
import { LOGIN_PATH } from '@mud/foundation';
import { Button, Checkbox, Input, InputPassword, RadioGroup } from 'antdv-next';

defineOptions({ name: 'Install' });

const router = useRouter();

const status = ref<InstallApiNs.InstallStatus>();
const precheck = ref<InstallApiNs.PrecheckResult>();
const loading = ref(true);
const tokenGate = ref(false);
const tokenInput = ref('');
const tokenChecking = ref(false);
const step = ref(0);

type DatabaseProvider =
  'mysql' | 'oracle' | 'postgresql' | 'sqlite' | 'sqlserver';

const providerOptions: { label: string; value: DatabaseProvider }[] = [
  { label: 'MySQL', value: 'mysql' },
  { label: 'SQL Server', value: 'sqlserver' },
  { label: 'PostgreSQL', value: 'postgresql' },
  { label: 'Oracle', value: 'oracle' },
  { label: 'SQLite（本地文件）', value: 'sqlite' },
];

const providerLabels: Record<DatabaseProvider, string> = {
  mysql: 'MySQL',
  oracle: 'Oracle',
  postgresql: 'PostgreSQL',
  sqlite: 'SQLite',
  sqlserver: 'SQL Server',
};

const providerPorts: Record<DatabaseProvider, number> = {
  mysql: 3306,
  sqlserver: 1433,
  postgresql: 5432,
  oracle: 1521,
  sqlite: 0,
};

// 各数据库默认库名（MySQL 的连字符在 PostgreSQL/Oracle 中不合法）
const providerDatabaseDefaults: Record<DatabaseProvider, string> = {
  mysql: 'mud-admin-plus',
  sqlserver: 'mud-admin-plus',
  postgresql: 'mud_admin_plus',
  oracle: 'MUD_ADMIN_PLUS',
  sqlite: '',
};

const database = reactive({
  provider: 'mysql' as DatabaseProvider,
  host: '127.0.0.1',
  port: '3306',
  database: 'mud-admin-plus',
  sqlitePath: '',
  userName: '',
  password: '',
  autoCreateDatabase: true,
});

const redis = reactive({
  host: '127.0.0.1',
  port: '6379',
  password: '',
  database: '0',
});

const admin = reactive({
  userName: 'admin',
  nickName: '系统管理员',
  password: '',
  confirmPassword: '',
  email: '',
});

const databaseTest = ref<InstallApiNs.InstallTestResult>();
const redisTest = ref<InstallApiNs.InstallTestResult>();
const testingDatabase = ref(false);
const testingRedis = ref(false);
// 连接配置来源：部署配置（appsettings.json / 环境变量）或向导手工填写
const connectionSource = ref<'current' | 'manual'>('manual');
const confirmed = ref(false);
// 演示数据默认不写入：生产安装不应带已知口令的演示账号与示例业务数据，装完可在「模块数据」补装
const demoData = ref(false);
const executing = ref(false);
const downloading = ref(false);

// 连接参数一旦变化，之前的测试结果立即失效，避免用旧结果继续下一步
let databaseTestSeq = 0;
let redisTestSeq = 0;
watch(database, () => {
  databaseTestSeq++;
  databaseTest.value = undefined;
});
watch(redis, () => {
  redisTestSeq++;
  redisTest.value = undefined;
});

let pollTimer: number | undefined;
const managed = computed(() => status.value?.mode === 'managed');
const installed = computed(() => status.value?.status === 'installed');
const failed = computed(() => status.value?.status === 'failed');
const installing = computed(() => status.value?.status === 'installing');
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
const connectionSourceOptions: {
  label: string;
  value: 'current' | 'manual';
}[] = [
  { label: '使用部署配置中的连接（推荐）', value: 'current' },
  { label: '在向导中手工填写', value: 'manual' },
];

// 切换数据库类型时同步默认端口；Oracle 必须提前建库，不允许自动创建
watch(
  () => database.provider,
  (provider, previous) => {
    database.port = String(providerPorts[provider] || 3306);
    database.autoCreateDatabase = provider !== 'oracle';
    // 仍是上一个类型的默认库名时，切到新类型的默认库名，避免沿用非法名称
    if (
      !database.database ||
      database.database === providerDatabaseDefaults[previous]
    ) {
      database.database = providerDatabaseDefaults[provider];
    }
  },
  { flush: 'sync' },
);

const stepTitles = ['数据库', '缓存', '管理员', '执行'];
const stepNames = ['数据库配置', '缓存配置', '管理员账号', '确认并执行安装'];
// 每步一句话目标：回答"这一步要做什么"，避免用户只看标题猜
const stepDescriptions = [
  '选择数据库类型，填写连接信息并验证连通性',
  '配置 Redis 缓存，登录会话与分布式锁依赖它',
  '创建系统超级管理员账号',
  '核对配置、执行安装并查看进度',
];
const stepCount = stepTitles.length;
const progressPercent = computed(() =>
  Math.round(((step.value + 1) / stepCount) * 100),
);

const activeStepHint = computed(() => stepNames[step.value] ?? '');

const databaseSummary = computed(() => {
  if (fieldsLocked.value) {
    const connection = status.value?.currentConfig;
    const provider = (connection?.databaseProvider ||
      'mysql') as DatabaseProvider;
    return provider === 'sqlite'
      ? `SQLite ${connection?.databaseName ?? ''}`
      : `${providerLabels[provider]} ${connection?.databaseHost ?? ''}:${
          connection?.databasePort ?? ''
        }/${connection?.databaseName ?? ''}`;
  }
  return database.provider === 'sqlite'
    ? `SQLite ${database.sqlitePath}`
    : `${providerLabels[database.provider]} ${database.host}:${database.port}/${
        database.database
      }`;
});

const adminError = computed(() => validateAdmin());

function databasePayload(): InstallApiNs.DatabaseConfig {
  if (database.provider === 'sqlite') {
    return {
      provider: 'sqlite',
      host: '',
      port: 0,
      database: database.sqlitePath.trim(),
      userName: '',
      password: '',
      autoCreateDatabase: database.autoCreateDatabase,
    };
  }
  return {
    provider: database.provider,
    host: database.host,
    port: Number(database.port) || providerPorts[database.provider],
    database: database.database,
    userName: database.userName,
    password: database.password,
    autoCreateDatabase: database.autoCreateDatabase,
  };
}

function redisPayload(): InstallApiNs.RedisConfig {
  return {
    ...redis,
    port: Number(redis.port) || 6379,
    database: Number(redis.database) || 0,
  };
}

const canNext = computed(() => {
  if (step.value === 0) {
    return fieldsLocked.value || databaseTest.value?.success === true;
  }
  if (step.value === 1) {
    return fieldsLocked.value || redisTest.value?.success === true;
  }
  if (step.value === 2) {
    return !adminError.value;
  }
  return true;
});

function validateAdmin(): string {
  if (!/^[A-Za-z][A-Za-z0-9_]{3,29}$/.test(admin.userName)) {
    return '用户名需 4-30 位，以字母开头，只能包含字母、数字和下划线';
  }
  if (!admin.nickName.trim() || admin.nickName.length > 30) {
    return '昵称需 1-30 个字符';
  }
  if (admin.password.length < 8 || admin.password.length > 30) {
    return '密码需 8-30 位';
  }
  if (!/[A-Za-z]/.test(admin.password) || !/\d/.test(admin.password)) {
    return '密码必须同时包含字母和数字';
  }
  if (admin.password.toLowerCase() === admin.userName.toLowerCase()) {
    return '密码不能与用户名相同';
  }
  if (admin.password !== admin.confirmPassword) {
    return '两次输入的密码不一致';
  }
  if (admin.email && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(admin.email)) {
    return '邮箱格式不正确';
  }
  return '';
}

function applyCurrentConnection(connection?: InstallApiNs.InstallConnection) {
  if (!connection) {
    return;
  }
  const provider = connection.databaseProvider;
  database.provider =
    provider && provider in providerLabels
      ? (provider as DatabaseProvider)
      : 'mysql';
  if (database.provider === 'sqlite') {
    database.sqlitePath = connection.databaseName || database.sqlitePath;
  } else {
    database.host = connection.databaseHost || database.host;
    database.port = String(connection.databasePort || database.port);
    database.database = connection.databaseName || database.database;
    database.userName = connection.databaseUserName || database.userName;
  }
  redis.host = connection.redisHost || redis.host;
  redis.port = String(connection.redisPort || redis.port);
  redis.database = String(connection.redisDatabase ?? redis.database);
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
      applyCurrentConnection(status.value.currentConfig);
    }
    if (status.value.status === 'installed') {
      stopPolling();
    } else if (status.value.status === 'installing') {
      step.value = 3;
      startPolling();
    } else if (status.value.status === 'failed') {
      // 密码不会落盘，刷新后重试需要重新填写连接信息与管理员密码
      step.value = initial ? 0 : 3;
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

async function loadPrecheck() {
  try {
    const result = await precheckInstallApi();
    precheck.value = decoratePrecheck(result);
  } catch {
    precheck.value = undefined;
  }
}

/** 追加浏览器与服务器时间偏差提示（仅警告，不阻断）。 */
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
      name: '时钟同步',
      level: skewed ? 'warn' : 'pass',
      message: skewed
        ? `服务器与浏览器时间相差约 ${Math.round(
            diffMinutes,
          )} 分钟，可能影响任务执行和令牌校验`
        : '时间偏差正常',
    });
  }
  return { ...result, items };
}

function startPolling() {
  stopPolling();
  pollTimer = window.setInterval(async () => {
    await loadStatus();
    if (status.value?.status !== 'installing') {
      stopPolling();
    }
  }, 2000);
}

function stopPolling() {
  if (pollTimer) {
    window.clearInterval(pollTimer);
    pollTimer = undefined;
  }
}

async function submitToken() {
  const token = tokenInput.value.trim();
  if (!token) {
    window.message.warning('请输入安装令牌');
    return;
  }

  tokenChecking.value = true;
  try {
    await verifyInstallTokenApi(token);
    tokenGate.value = false;
    window.message.success('令牌校验通过');
    await Promise.all([loadStatus(), loadPrecheck()]);
  } catch (error: any) {
    window.message.error(
      error?.message || '安装令牌不正确，请核对服务启动日志中的令牌',
    );
  } finally {
    tokenChecking.value = false;
  }
}

async function testDatabase() {
  testingDatabase.value = true;
  databaseTest.value = undefined;
  const seq = ++databaseTestSeq;
  const payload = databasePayload();
  try {
    const result = await testInstallDatabaseApi(payload);
    // 测试期间参数被修改时丢弃过期结果
    if (seq !== databaseTestSeq) {
      return;
    }
    databaseTest.value = result;
    if (result.success) {
      window.message.success('数据库连接成功');
    } else {
      window.message.warning(result.message);
    }
  } catch (error: any) {
    if (seq !== databaseTestSeq) {
      return;
    }
    databaseTest.value = {
      success: false,
      message: error?.message || '数据库连接测试失败',
    };
  } finally {
    testingDatabase.value = false;
  }
}

async function testRedis() {
  testingRedis.value = true;
  redisTest.value = undefined;
  const seq = ++redisTestSeq;
  const payload = redisPayload();
  try {
    const result = await testInstallRedisApi(payload);
    // 测试期间参数被修改时丢弃过期结果
    if (seq !== redisTestSeq) {
      return;
    }
    redisTest.value = result;
    if (result.success) {
      window.message.success('缓存连接成功');
    } else {
      window.message.warning(result.message);
    }
  } catch (error: any) {
    if (seq !== redisTestSeq) {
      return;
    }
    redisTest.value = {
      success: false,
      message: error?.message || '缓存连接测试失败',
    };
  } finally {
    testingRedis.value = false;
  }
}

function generatePassword() {
  const letters = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz';
  const digits = '23456789';
  const all = letters + digits;
  const bytes = crypto.getRandomValues(new Uint8Array(14));
  let password = '';
  for (let index = 0; index < 12; index++) {
    password += all[bytes[index]! % all.length];
  }
  // 确保同时包含字母与数字
  password =
    letters[bytes[12]! % letters.length]! +
    password +
    digits[bytes[13]! % digits.length]!;
  admin.password = password;
  admin.confirmPassword = password;
  navigator.clipboard?.writeText(password).then(
    () => window.message.success('已生成强密码并复制到剪贴板，请妥善保存'),
    () => window.message.success('已生成强密码，请妥善保存'),
  );
}

function goTo(target: number) {
  if (target === step.value) {
    return;
  }
  // 返回管理员步骤之前时清空密码，避免长时间驻留
  if (target < 2) {
    admin.password = '';
    admin.confirmPassword = '';
  }
  // 离开执行步骤后需要重新确认配置
  if (target !== 3) {
    confirmed.value = false;
  }
  step.value = target;
}

async function startInstall() {
  if (!confirmed.value) {
    window.message.warning('请先确认配置无误');
    return;
  }
  const error = validateAdmin();
  if (error) {
    window.message.warning(error);
    step.value = 2;
    return;
  }

  executing.value = true;
  try {
    status.value = await executeInstallApi({
      database: databasePayload(),
      redis: redisPayload(),
      admin: {
        userName: admin.userName,
        nickName: admin.nickName,
        password: admin.password,
        email: admin.email || undefined,
      },
      confirm: true,
      // 复用部署配置时服务端直接读取 appsettings.json / 环境变量中的连接串
      useCurrentConfig: fieldsLocked.value,
      demoData: demoData.value,
    });
    step.value = 3;
    startPolling();
  } catch (error: any) {
    window.message.error(error?.message || '启动安装失败，请稍后重试');
  } finally {
    executing.value = false;
  }
}

async function download(kind: 'logs' | 'report') {
  downloading.value = true;
  try {
    await downloadInstallFile(kind);
  } catch (error: any) {
    window.message.error(error?.message || '下载失败');
  } finally {
    downloading.value = false;
  }
}

function goLogin() {
  // 安装已完成，清空路由守卫里的安装状态缓存，避免旧状态把用户送回向导
  invalidateInstallStatusCache();
  router.replace(LOGIN_PATH);
}

function stepState(index: number): string {
  const current = status.value;
  if (current?.status === 'installed') {
    return 'success';
  }
  if (index < step.value) {
    return 'success';
  }
  if (index === step.value) {
    return current?.status === 'failed' ? 'failed' : 'active';
  }
  return 'waiting';
}

onMounted(async () => {
  await loadStatus(true);
  if (!tokenGate.value && !installed.value) {
    await loadPrecheck();
    if (installing.value) {
      startPolling();
    }
  }
});

onBeforeUnmount(stopPolling);
</script>

<template>
  <div class="install-page">
    <div class="install-shell">
      <header class="install-header">
        <div class="brand-block">
          <p class="install-brand">{{ BRAND_NAME }}</p>
          <h1 class="install-title">系统安装向导</h1>
          <p class="install-subtitle">
            首次部署请完成数据库、缓存与管理员配置，安装完成后即可登录使用。
          </p>
        </div>
        <div class="install-meta">
          <span class="mode-chip">{{ managed ? '托管部署' : '单机部署' }}</span>
          <span class="mode-chip subtle"
            >v{{ status?.version || '1.0.0' }}</span
          >
        </div>
      </header>

      <div v-if="loading" class="install-loading">正在读取安装状态…</div>

      <!-- 令牌校验 -->
      <section v-else-if="tokenGate" class="center-panel">
        <div class="panel-icon info">令牌</div>
        <h2 class="center-title">输入安装令牌</h2>
        <p class="center-tip">
          安装令牌可在服务启动日志中获取。若您从服务器本机访问该页面，通常无需输入令牌。
        </p>
        <div class="token-row">
          <Input
            v-model:value="tokenInput"
            :disabled="tokenChecking"
            placeholder="请输入安装令牌"
            size="large"
            @press-enter="submitToken"
          />
          <Button
            type="primary"
            size="large"
            :loading="tokenChecking"
            @click="submitToken"
          >
            校验令牌
          </Button>
        </div>
        <p v-if="status?.locked" class="inline-error">
          连续校验失败次数过多，安装入口已临时锁定，请稍后再试。
        </p>
      </section>

      <!-- 安装完成 -->
      <section v-else-if="installed" class="center-panel">
        <div class="panel-icon success">✓</div>
        <h2 class="center-title">安装完成</h2>
        <p class="center-tip">
          管理员账号
          <strong>{{ status?.adminUserName }}</strong>
          已创建，请使用安装时设置的密码登录。
        </p>

        <div v-if="status?.requiresRestart" class="notice warn center-notice">
          <p class="notice-title">还需要重启服务</p>
          <p class="notice-body">{{ status?.restartHint }}</p>
        </div>
        <div
          v-else-if="status?.restartHint"
          class="notice success center-notice"
        >
          <p class="notice-title">无需重启</p>
          <p class="notice-body">{{ status?.restartHint }}</p>
        </div>

        <p class="center-tip small">
          演示数据：{{
            status?.demoData
              ? '已写入（test / test1，初始密码 666666，请及时修改）'
              : '未写入（可在「系统工具 → 模块数据」导入）'
          }}
        </p>

        <div class="complete-actions">
          <Button type="primary" size="large" @click="goLogin">
            前往登录
          </Button>
          <Button
            size="large"
            :loading="downloading"
            @click="download('report')"
          >
            下载安装报告
          </Button>
        </div>

        <p class="center-tip small">
          安装入口已关闭。对象存储、邮件、消息队列等配置请在登录后到后台设置。
        </p>
      </section>

      <!-- 向导主体：左侧步骤导航 + 右侧步骤内容 -->
      <div v-else class="wizard">
        <aside class="wizard-nav" aria-label="安装步骤">
          <ol class="step-list">
            <li
              v-for="(title, index) in stepTitles"
              :key="title"
              class="step-item"
              :class="stepState(index)"
            >
              <span class="step-index">{{
                stepState(index) === 'success' ? '✓' : index + 1
              }}</span>
              <span class="step-text">
                <span class="step-label">{{ title }}</span>
                <span class="step-desc">{{ stepDescriptions[index] }}</span>
              </span>
            </li>
          </ol>
          <div class="nav-meta">
            <span class="nav-meta-label">安装进度</span>
            <div class="nav-progress">
              <span :style="{ width: `${progressPercent}%` }" />
            </div>
            <span class="nav-meta-value">{{ step + 1 }} / {{ stepCount }}</span>
          </div>
        </aside>

        <div class="wizard-main">
          <div class="wizard-heading">
            <p class="wizard-eyebrow">第 {{ step + 1 }} / {{ stepCount }} 步</p>
            <h2 class="step-title">{{ activeStepHint }}</h2>
          </div>

          <!-- 第一步：数据库 -->
          <section v-if="step === 0" class="step-panel">
            <div
              v-if="
                failed &&
                !fieldsLocked &&
                !database.password &&
                !database.sqlitePath
              "
              class="notice warn"
            >
              上次安装未完成，已完成的步骤会自动跳过。出于安全考虑，请重新填写数据库与缓存密码后继续。
            </div>
            <div v-if="managed" class="notice warn">
              当前配置由部署环境管理，向导不会修改连接配置，仅用于展示与初始化。
            </div>

            <div v-else-if="currentConfigAvailable" class="field-group">
              <div class="group-head">
                <h3>连接配置来源</h3>
                <p class="group-hint">
                  检测到部署配置（appsettings.json
                  或环境变量）中已填写连接，可直接复用，无需重输密码。
                </p>
              </div>
              <RadioGroup
                v-model:value="connectionSource"
                :options="connectionSourceOptions"
                button-style="solid"
                option-type="button"
              />
              <p v-if="useCurrentConfig" class="notice info">
                已检测到部署配置中的数据库与缓存连接，无需重新填写密码。若数据库为空，安装将自动建表并写入基础数据；现有表若全部属于本系统（服务启动时已自动同步）也会按缺失补齐。
              </p>
              <p v-else class="notice subtle">
                手工填写时需输入完整的数据库与缓存密码；如需直接使用部署配置，请切换回“使用部署配置中的连接”。
              </p>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>数据库类型</h3>
                <p class="group-hint">
                  建表语句按所选方言生成；切换类型会自动带出默认端口与库名。
                </p>
              </div>
              <RadioGroup
                v-model:value="database.provider"
                :disabled="fieldsLocked"
                :options="providerOptions"
                button-style="solid"
                option-type="button"
              />
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>连接信息</h3>
                <p class="group-hint">
                  {{
                    fieldsLocked
                      ? '连接来自部署配置，此处仅展示，不可修改。'
                      : database.provider === 'sqlite'
                        ? '填写数据库文件的绝对路径；文件不存在时按下方选项决定是否自动创建。'
                        : '均为必填；密码只在本次安装中使用，不会保存在浏览器。'
                  }}
                </p>
              </div>

              <div v-if="database.provider !== 'sqlite'" class="field-grid">
                <div class="endpoint-row">
                  <label class="field">
                    主机
                    <Input
                      v-model:value="database.host"
                      :disabled="fieldsLocked"
                      size="large"
                    />
                  </label>
                  <label class="field">
                    端口
                    <Input
                      v-model:value="database.port"
                      :disabled="fieldsLocked"
                      size="large"
                      type="number"
                    />
                  </label>
                  <label class="field">
                    {{
                      database.provider === 'oracle'
                        ? '服务名 / Schema'
                        : '数据库名'
                    }}
                    <Input
                      v-model:value="database.database"
                      :disabled="fieldsLocked"
                      size="large"
                    />
                  </label>
                </div>
                <label class="field">
                  用户名
                  <Input
                    v-model:value="database.userName"
                    :disabled="fieldsLocked"
                    size="large"
                  />
                </label>
                <label class="field">
                  密码
                  <InputPassword
                    v-model:value="database.password"
                    :disabled="fieldsLocked"
                    placeholder="数据库密码"
                    size="large"
                  />
                </label>
                <div class="field-check full">
                  <Checkbox
                    v-model:checked="database.autoCreateDatabase"
                    :disabled="fieldsLocked || database.provider === 'oracle'"
                  >
                    {{
                      database.provider === 'oracle'
                        ? 'Oracle 需提前创建用户/Schema，不支持自动创建'
                        : '数据库不存在时自动创建（需要建库权限）'
                    }}
                  </Checkbox>
                </div>
              </div>

              <div v-else class="field-grid">
                <label class="field full">
                  数据库文件路径
                  <Input
                    v-model:value="database.sqlitePath"
                    :disabled="fieldsLocked"
                    placeholder="例如：D:/mudadmin-data/mudadmin.db"
                    size="large"
                  />
                </label>
                <div class="field-check full">
                  <Checkbox
                    v-model:checked="database.autoCreateDatabase"
                    :disabled="fieldsLocked"
                  >
                    数据库文件不存在时自动创建（自动创建所在目录）
                  </Checkbox>
                </div>
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>连通性验证</h3>
                <p class="group-hint">
                  {{
                    fieldsLocked
                      ? '执行安装时服务端会再次校验数据库可用性。'
                      : '测试通过后才能进入下一步。'
                  }}
                </p>
              </div>
              <div v-if="fieldsLocked" class="notice subtle">
                直接使用部署配置中的连接；执行安装时会再次校验数据库与缓存可用性。
              </div>
              <template v-else>
                <div class="test-row">
                  <Button :loading="testingDatabase" @click="testDatabase">
                    {{ databaseTest ? '重新测试' : '测试连接' }}
                  </Button>
                  <span
                    v-if="databaseTest"
                    class="test-flag"
                    :class="databaseTest.success ? 'ok' : 'fail'"
                  >
                    {{ databaseTest.success ? '连接成功' : '连接失败' }}
                  </span>
                </div>
                <div
                  v-if="databaseTest"
                  class="test-card"
                  :class="databaseTest.success ? 'ok' : 'fail'"
                >
                  <p class="test-card-title">{{ databaseTest.message }}</p>
                  <p v-if="databaseTest.detail" class="test-card-detail">
                    {{ databaseTest.detail }}
                  </p>
                  <p
                    v-if="!databaseTest.success && databaseTest.advice"
                    class="test-card-advice"
                  >
                    建议：{{ databaseTest.advice }}
                  </p>
                </div>
              </template>
            </div>
          </section>

          <!-- 第二步：缓存 -->
          <section v-else-if="step === 1" class="step-panel">
            <div v-if="managed" class="notice warn">
              当前配置由部署环境管理，向导不会修改连接配置。
            </div>
            <div v-else-if="useCurrentConfig" class="notice info">
              缓存连接同样来自部署配置，执行安装时会自动校验连通性与认证。
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>缓存连接</h3>
                <p class="group-hint">
                  缓存用于登录会话、分布式锁与跨节点推送，不可用时系统无法登录。
                </p>
              </div>
              <div class="field-grid">
                <div class="endpoint-row">
                  <label class="field">
                    主机
                    <Input
                      v-model:value="redis.host"
                      :disabled="fieldsLocked"
                      size="large"
                    />
                  </label>
                  <label class="field">
                    端口
                    <Input
                      v-model:value="redis.port"
                      :disabled="fieldsLocked"
                      size="large"
                      type="number"
                    />
                  </label>
                  <label class="field">
                    DB 编号
                    <Input
                      v-model:value="redis.database"
                      :disabled="fieldsLocked"
                      size="large"
                      type="number"
                    />
                  </label>
                </div>
                <label class="field full">
                  密码
                  <InputPassword
                    v-model:value="redis.password"
                    :disabled="fieldsLocked"
                    placeholder="没有密码时留空"
                    size="large"
                  />
                </label>
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>连通性验证</h3>
                <p class="group-hint">
                  {{
                    fieldsLocked
                      ? '执行安装时服务端会再次校验缓存可用性。'
                      : '测试通过后才能进入下一步。'
                  }}
                </p>
              </div>
              <div v-if="fieldsLocked" class="notice subtle">
                直接使用部署配置中的缓存连接；执行安装时会再次校验。
              </div>
              <template v-else>
                <div class="test-row">
                  <Button :loading="testingRedis" @click="testRedis">
                    {{ redisTest ? '重新测试' : '测试连接' }}
                  </Button>
                  <span
                    v-if="redisTest"
                    class="test-flag"
                    :class="redisTest.success ? 'ok' : 'fail'"
                  >
                    {{ redisTest.success ? '连接成功' : '连接失败' }}
                  </span>
                </div>
                <div
                  v-if="redisTest"
                  class="test-card"
                  :class="redisTest.success ? 'ok' : 'fail'"
                >
                  <p class="test-card-title">{{ redisTest.message }}</p>
                  <p v-if="redisTest.detail" class="test-card-detail">
                    {{ redisTest.detail }}
                  </p>
                  <p
                    v-if="!redisTest.success && redisTest.advice"
                    class="test-card-advice"
                  >
                    建议：{{ redisTest.advice }}
                  </p>
                </div>
              </template>
            </div>
          </section>

          <!-- 第三步：管理员 -->
          <section v-else-if="step === 2" class="step-panel">
            <div class="field-group">
              <div class="group-head">
                <h3>账号信息</h3>
                <p class="group-hint">
                  该账号拥有全部权限，创建后请立即妥善保管密码。
                </p>
              </div>
              <div class="field-grid">
                <label class="field">
                  用户名
                  <Input v-model:value="admin.userName" size="large" />
                </label>
                <label class="field">
                  昵称
                  <Input v-model:value="admin.nickName" size="large" />
                </label>
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>登录密码</h3>
                <p class="group-hint">
                  8-30 位，需同时包含字母与数字，且不能与用户名相同。
                </p>
              </div>
              <div class="field-grid">
                <label class="field">
                  密码
                  <InputPassword
                    v-model:value="admin.password"
                    placeholder="8-30 位，含字母和数字"
                    size="large"
                  />
                </label>
                <label class="field">
                  确认密码
                  <InputPassword
                    v-model:value="admin.confirmPassword"
                    size="large"
                  />
                </label>
              </div>
              <div class="field-actions">
                <Button @click="generatePassword">生成强密码</Button>
                <span class="group-hint"
                  >密码仅在安装时展示一次，请妥善保存。</span
                >
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>联系方式</h3>
                <p class="group-hint">可选，用于接收系统通知与告警邮件。</p>
              </div>
              <div class="field-grid">
                <label class="field full">
                  邮箱（可选）
                  <Input
                    v-model:value="admin.email"
                    placeholder="用于接收系统通知"
                    size="large"
                  />
                </label>
              </div>
            </div>

            <p v-if="adminError" class="inline-error">{{ adminError }}</p>
          </section>

          <!-- 第四步：执行 -->
          <section v-else class="step-panel">
            <div class="field-group">
              <div class="group-head">
                <h3>配置摘要</h3>
                <p class="group-hint">
                  请核对以下信息；如需调整，可返回上一步修改。
                </p>
              </div>
              <div class="summary-grid">
                <div class="summary-item">
                  <span>数据库</span>
                  <strong>{{ databaseSummary }}</strong>
                </div>
                <div class="summary-item">
                  <span>缓存</span>
                  <strong
                    >{{
                      fieldsLocked
                        ? status?.currentConfig?.redisHost
                        : redis.host
                    }}:{{
                      fieldsLocked
                        ? status?.currentConfig?.redisPort
                        : redis.port
                    }}</strong
                  >
                </div>
                <div class="summary-item">
                  <span>管理员</span>
                  <strong>{{ admin.userName }}（{{ admin.nickName }}）</strong>
                </div>
                <div class="summary-item">
                  <span>部署形态</span>
                  <strong>{{ managed ? '容器/托管部署' : '单机部署' }}</strong>
                </div>
                <div class="summary-item full">
                  <span>连接配置来源</span>
                  <strong>{{
                    fieldsLocked
                      ? '部署配置（appsettings.json / 环境变量）'
                      : '向导填写'
                  }}</strong>
                </div>
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>演示数据</h3>
                <p class="group-hint">
                  演示部门与岗位、演示账号 test / test1（初始密码
                  666666）、请假示例流程与示例单据规则。生产环境建议不勾选；装完可在「系统工具
                  → 模块数据」补装。
                </p>
              </div>
              <Checkbox v-model:checked="demoData">
                同时写入演示数据（试用/演示环境推荐）
              </Checkbox>
            </div>

            <div v-if="precheck" class="field-group">
              <div class="group-head">
                <h3>环境预检</h3>
                <p class="group-hint">
                  安装前的环境自检结果，警告项不阻断安装。
                </p>
              </div>
              <div class="precheck-list">
                <span
                  v-for="item in precheck.items"
                  :key="item.key"
                  class="precheck-item"
                  :class="item.level"
                >
                  <span class="precheck-dot" />
                  {{ item.name }}：{{ item.message }}
                </span>
              </div>
            </div>

            <div class="field-group">
              <div class="group-head">
                <h3>执行进度</h3>
                <p class="group-hint">
                  安装过程由服务端自动执行，请保持页面打开。
                </p>
              </div>
              <div class="progress-list">
                <div
                  v-for="item in status?.steps || []"
                  :key="item.key"
                  class="progress-item"
                  :class="item.status"
                >
                  <span class="dot" />
                  <span class="progress-name">{{ item.name }}</span>
                  <span class="progress-message">{{ item.message }}</span>
                  <span v-if="item.elapsedMs" class="progress-time">
                    {{ item.elapsedMs }} ms
                  </span>
                </div>
              </div>
            </div>

            <div v-if="status?.error" class="error-box">
              <p class="error-title">{{ status.error.message }}</p>
              <p class="error-advice">{{ status.error.advice }}</p>
              <div class="error-actions">
                <Button
                  size="small"
                  :loading="downloading"
                  @click="download('logs')"
                >
                  下载安装日志
                </Button>
              </div>
            </div>
          </section>

          <!-- 吸底操作栏：位置固定，不随内容长度跳动；执行步骤把"确认"与主按钮放在一起 -->
          <footer class="wizard-actions">
            <p class="actions-meta">
              <span class="actions-step">{{ step + 1 }} / {{ stepCount }}</span>
              <span class="actions-name">{{ stepTitles[step] }}</span>
            </p>
            <div class="actions-buttons">
              <Checkbox
                v-if="step === 3"
                v-model:checked="confirmed"
                class="confirm-check"
              >
                我已确认配置无误
              </Checkbox>
              <Button
                v-if="step > 0 && step < 3"
                size="large"
                @click="goTo(step - 1)"
              >
                上一步
              </Button>
              <Button v-if="failed && step === 3" size="large" @click="goTo(0)">
                返回修改
              </Button>
              <Button
                v-if="step < 3"
                type="primary"
                size="large"
                :disabled="!canNext"
                @click="goTo(step + 1)"
              >
                下一步
              </Button>
              <Button
                v-else
                type="primary"
                size="large"
                :disabled="!confirmed || installing"
                :loading="executing || installing"
                @click="startInstall"
              >
                {{
                  failed ? '重试安装' : installing ? '正在安装…' : '开始安装'
                }}
              </Button>
            </div>
          </footer>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
/* —— 页面骨架：一张卡片承载整个向导，宽屏内部再分「步骤导航 + 内容」两栏 —— */
.install-page {
  min-height: 100vh;
  padding: 48px 16px;
  background:
    radial-gradient(circle at 12% 18%, rgb(59 130 246 / 18%), transparent 42%),
    radial-gradient(circle at 88% 8%, rgb(16 185 129 / 14%), transparent 38%),
    var(--background, #f5f7fb);
}

.install-shell {
  width: min(1080px, 100%);
  padding: 32px 36px 24px;
  margin: 0 auto;
  background: var(--card, #fff);
  border: 1px solid var(--border, #e5e7eb);
  border-radius: 20px;
  box-shadow: 0 24px 60px -32px rgb(15 23 42 / 30%);
}

.install-header {
  display: flex;
  gap: 24px;
  align-items: flex-start;
  justify-content: space-between;
  padding-bottom: 20px;
  border-bottom: 1px solid var(--border, #e5e7eb);
}

.install-brand {
  margin: 0 0 6px;
  font-size: 12px;
  font-weight: 700;
  color: var(--primary, #2563eb);
  text-transform: uppercase;
  letter-spacing: 0.14em;
}

.install-title {
  margin: 0;
  font-size: 26px;
  font-weight: 700;
  color: var(--foreground, #0f172a);
}

.install-subtitle {
  max-width: 560px;
  margin: 8px 0 0;
  font-size: 13px;
  line-height: 1.7;
  color: var(--muted-foreground, #64748b);
}

.install-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  justify-content: flex-end;
}

.mode-chip {
  padding: 5px 12px;
  font-size: 12px;
  font-weight: 600;
  color: var(--primary, #2563eb);
  background: rgb(37 99 235 / 10%);
  border-radius: 999px;
}

.mode-chip.subtle {
  color: var(--muted-foreground, #64748b);
  background: rgb(100 116 139 / 10%);
}

.install-loading {
  padding: 72px 0;
  color: var(--muted-foreground, #64748b);
  text-align: center;
}

/* —— 令牌校验 / 安装完成：居中单栏 —— */
.center-panel {
  max-width: 560px;
  padding: 48px 0 24px;
  margin: 0 auto;
  text-align: center;
}

.panel-icon {
  display: grid;
  place-items: center;
  width: 56px;
  height: 56px;
  margin: 0 auto 16px;
  font-size: 20px;
  font-weight: 700;
  border-radius: 50%;
}

.panel-icon.info {
  color: var(--primary, #2563eb);
  background: rgb(37 99 235 / 10%);
}

.panel-icon.success {
  color: #fff;
  background: #16a34a;
}

.center-title {
  margin: 0 0 8px;
  font-size: 24px;
}

.center-tip {
  margin: 0 0 22px;
  font-size: 13px;
  line-height: 1.7;
  color: var(--muted-foreground, #64748b);
}

.center-tip.small {
  margin: 18px 0 0;
  font-size: 12px;
}

.center-notice {
  margin: 20px 0 0;
  text-align: left;
}

.token-row {
  display: flex;
  gap: 12px;
}

.complete-actions {
  display: flex;
  gap: 12px;
  justify-content: center;
  margin: 24px 0 0;
}

/* —— 向导两栏 —— */
.wizard {
  display: grid;
  grid-template-columns: 240px minmax(0, 1fr);
  gap: 32px;
  padding-top: 24px;
}

.wizard-nav {
  position: sticky;
  top: 24px;
  display: flex;
  flex-direction: column;
  gap: 16px;
  align-self: start;

  /* 窄屏横向步骤条会撑宽栅格，必须显式允许收缩，否则整页右侧被裁切 */
  min-width: 0;
}

.step-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 0;
  margin: 0;
  list-style: none;
}

.step-item {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  padding: 10px 12px;
  color: var(--muted-foreground, #64748b);
  border: 1px solid transparent;
  border-radius: 12px;
}

.step-item.active {
  color: var(--primary, #2563eb);
  background: rgb(37 99 235 / 8%);
  border-color: rgb(37 99 235 / 20%);
}

.step-item.success {
  color: #15803d;
}

.step-item.failed {
  color: #b91c1c;
}

.step-index {
  display: grid;
  flex: none;
  place-items: center;
  width: 24px;
  height: 24px;
  font-size: 12px;
  font-weight: 700;
  background: rgb(100 116 139 / 12%);
  border-radius: 50%;
}

.step-item.active .step-index {
  color: #fff;
  background: var(--primary, #2563eb);
}

.step-item.success .step-index {
  color: #fff;
  background: #16a34a;
}

.step-item.failed .step-index {
  color: #fff;
  background: #dc2626;
}

.step-text {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.step-label {
  font-size: 14px;
  font-weight: 600;
  color: inherit;
}

.step-desc {
  font-size: 12px;
  line-height: 1.5;
  color: var(--muted-foreground, #94a3b8);
}

.step-item.active .step-desc {
  color: rgb(37 99 235 / 75%);
}

.nav-meta {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 12px 14px;
  background: rgb(100 116 139 / 5%);
  border-radius: 12px;
}

.nav-meta-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--muted-foreground, #64748b);
}

.nav-progress {
  height: 6px;
  overflow: hidden;
  background: rgb(100 116 139 / 14%);
  border-radius: 999px;
}

.nav-progress > span {
  display: block;
  height: 100%;
  background: linear-gradient(90deg, #2563eb, #22c55e);
  border-radius: 999px;
  transition: width 0.25s ease;
}

.nav-meta-value {
  font-size: 12px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--foreground, #0f172a);
}

.wizard-main {
  display: flex;
  flex-direction: column;
  gap: 20px;
  min-width: 0;

  /* 内容较短时也把吸底操作栏压到卡片底部，避免步骤 1 出现大片空白 */
  min-height: 620px;
}

.wizard-heading {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.wizard-eyebrow {
  margin: 0;
  font-size: 12px;
  font-weight: 600;
  color: var(--primary, #2563eb);
  text-transform: uppercase;
  letter-spacing: 0.08em;
}

.step-title {
  margin: 0;
  font-size: 22px;
  font-weight: 700;
  color: var(--foreground, #0f172a);
}

.step-panel {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

/* —— 字段分组卡：每步内部统一形态 —— */
.field-group {
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding: 20px;
  background: var(--card, #fff);
  border: 1px solid var(--border, #e5e7eb);
  border-radius: 16px;
}

.group-head {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.group-head h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--foreground, #0f172a);
}

.group-hint {
  margin: 0;
  font-size: 12px;
  font-weight: 400;
  line-height: 1.6;
  color: var(--muted-foreground, #64748b);
}

.field-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px 20px;
}

.full {
  grid-column: 1 / -1;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 8px;
  font-size: 13px;
  font-weight: 600;
  color: var(--foreground, #0f172a);
}

.field-check {
  display: flex;
  align-items: center;
}

/* 主机 / 端口 / 库名同一行：端口只需窄栏，两端等宽保证长主机名与库名可读 */
.endpoint-row {
  display: grid;
  grid-template-columns: minmax(0, 1.6fr) minmax(0, 0.8fr) minmax(0, 1.6fr);
  grid-column: 1 / -1;
  gap: 16px 20px;
}

.field-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
}

/* —— 提示 / 告警语义统一：warn 琥珀、info 蓝、subtle 中性、success 绿 —— */
.notice {
  padding: 12px 14px;
  font-size: 13px;
  line-height: 1.7;
  border: 1px solid var(--border, #e5e7eb);
  border-radius: 12px;
}

.notice p {
  margin: 0;
}

.notice.warn {
  color: #92400e;
  background: #fffbeb;
  border-color: #fcd34d;
}

.notice.info {
  color: #1e40af;
  background: #eff6ff;
  border-color: #bfdbfe;
}

.notice.subtle {
  color: var(--muted-foreground, #64748b);
  background: rgb(100 116 139 / 5%);
}

.notice.success {
  color: #166534;
  background: #f0fdf4;
  border-color: #86efac;
}

.notice-title {
  margin: 0 0 4px;
  font-weight: 600;
}

.notice-body {
  font-size: 13px;
}

.inline-error {
  margin: 0;
  font-size: 12px;
  line-height: 1.6;
  color: #b91c1c;
}

/* —— 连接测试：状态徽标 + 结论卡（结论/详情/建议同框） —— */
.test-row {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
}

.test-flag {
  padding: 3px 10px;
  font-size: 12px;
  font-weight: 600;
  border-radius: 999px;
}

.test-flag.ok {
  color: #15803d;
  background: rgb(22 163 74 / 12%);
}

.test-flag.fail {
  color: #b91c1c;
  background: rgb(220 38 38 / 12%);
}

.test-card {
  padding: 12px 14px;
  font-size: 13px;
  line-height: 1.6;
  border: 1px solid;
  border-radius: 12px;
}

.test-card.ok {
  color: #166534;
  background: #f0fdf4;
  border-color: #86efac;
}

.test-card.fail {
  color: #991b1b;
  background: #fef2f2;
  border-color: #fecaca;
}

.test-card-title {
  font-weight: 600;
}

.test-card-detail {
  margin-top: 4px;
  word-break: break-all;
  opacity: 0.85;
}

.test-card-advice {
  margin-top: 6px;
}

/* —— 执行步骤：摘要 / 预检 / 进度 / 错误 / 确认 —— */
.summary-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 16px;
}

.summary-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 12px 14px;
  background: rgb(100 116 139 / 5%);
  border-radius: 12px;
}

.summary-item > span {
  font-size: 12px;
  color: var(--muted-foreground, #64748b);
}

.summary-item strong {
  font-size: 14px;
  word-break: break-all;
}

.precheck-list {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.precheck-item {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  padding: 5px 10px;
  font-size: 12px;
  color: var(--muted-foreground, #64748b);
  background: rgb(100 116 139 / 6%);
  border-radius: 999px;
}

.precheck-dot {
  width: 6px;
  height: 6px;
  background: #16a34a;
  border-radius: 50%;
}

.precheck-item.warn {
  color: #92400e;
  background: #fef3c7;
}

.precheck-item.warn .precheck-dot {
  background: #d97706;
}

.precheck-item.block {
  color: #991b1b;
  background: #fee2e2;
}

.precheck-item.block .precheck-dot {
  background: #dc2626;
}

.progress-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.progress-item {
  display: flex;
  gap: 10px;
  align-items: center;
  padding: 10px 14px;
  font-size: 13px;
  background: rgb(100 116 139 / 4%);
  border-radius: 10px;
}

.progress-item .dot {
  flex: none;
  width: 8px;
  height: 8px;
  background: #cbd5e1;
  border-radius: 50%;
}

.progress-item.running {
  background: rgb(37 99 235 / 6%);
}

.progress-item.running .dot {
  background: #2563eb;
  animation: pulse 1.2s infinite;
}

.progress-item.success .dot {
  background: #16a34a;
}

.progress-item.failed .dot {
  background: #dc2626;
}

.progress-name {
  flex: none;
  font-weight: 600;
}

.progress-message {
  flex: 1;
  min-width: 0;
  color: var(--muted-foreground, #64748b);
  word-break: break-all;
}

.progress-time {
  flex: none;
  font-variant-numeric: tabular-nums;
  color: #94a3b8;
}

.error-box {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 16px 18px;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 12px;
}

.error-title {
  margin: 0;
  font-weight: 600;
  color: #b91c1c;
}

.error-advice {
  margin: 0;
  font-size: 13px;
  color: #7f1d1d;
}

.error-actions {
  display: flex;
  gap: 12px;
  margin-top: 6px;
}

.confirm-check {
  font-weight: 600;
}

/* —— 吸底操作栏：CTA 位置固定，与内容长度解耦 —— */
.wizard-actions {
  position: sticky;
  bottom: 0;
  display: flex;
  gap: 16px;
  align-items: center;
  justify-content: space-between;
  padding: 14px 0 6px;
  margin-top: auto;

  /* 不透明底色：滚动时内容从下方穿过而不会被半透明遮住 */
  background: var(--card, #fff);
  border-top: 1px solid var(--border, #e5e7eb);
}

.actions-meta {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin: 0;
}

.actions-step {
  font-size: 12px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  color: var(--primary, #2563eb);
}

.actions-name {
  font-size: 12px;
  color: var(--muted-foreground, #64748b);
}

.actions-buttons {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: flex-end;
}

@keyframes pulse {
  0%,
  100% {
    opacity: 1;
  }

  50% {
    opacity: 0.35;
  }
}

/* 平板 / 小窗口：步骤导航转为顶部横向，字段仍双列 */
@media (max-width: 1080px) {
  .wizard {
    grid-template-columns: 1fr;
    gap: 20px;
  }

  .wizard-nav {
    position: static;
  }

  .step-list {
    flex-direction: row;
    gap: 8px;
    padding-bottom: 4px;
    overflow-x: auto;
  }

  .step-item {
    flex: 1;
    min-width: 150px;
  }

  .step-desc,
  .nav-meta {
    display: none;
  }
}

/* 手机：单列 */
@media (max-width: 720px) {
  .install-shell {
    padding: 24px 20px 16px;
  }

  .install-header {
    flex-direction: column;
  }

  .field-grid,
  .endpoint-row,
  .summary-grid {
    grid-template-columns: 1fr;
  }

  .step-item {
    flex: 1 1 0;
    gap: 6px;
    min-width: 0;
    padding: 8px 6px;
  }

  .step-label {
    font-size: 12px;
    white-space: nowrap;
  }

  .wizard-actions {
    flex-direction: column;
    align-items: stretch;
  }

  /* 手机端标题区已显示"第 N / 4 步"，操作栏不再重复占一行 */
  .actions-meta {
    display: none;
  }

  .actions-buttons {
    justify-content: flex-end;
  }
}
</style>
