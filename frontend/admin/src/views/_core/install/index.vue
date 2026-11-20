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
import { LOGIN_PATH } from '@/constants';
import { invalidateInstallStatusCache } from '@/router/guard';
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
  mysql: 'ry-vue-plus',
  sqlserver: 'ry-vue-plus',
  postgresql: 'ry_vue_plus',
  oracle: 'RY_VUE_PLUS',
  sqlite: '',
};

const database = reactive({
  provider: 'mysql' as DatabaseProvider,
  host: '127.0.0.1',
  port: '3306',
  database: 'ry-vue-plus',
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
    : `${providerLabels[database.provider]} ${database.host}:${database.port}/${database.database}`;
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
        ? `服务器与浏览器时间相差约 ${Math.round(diffMinutes)} 分钟，可能影响任务执行和令牌校验`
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
        <div>
          <p class="install-brand">RuoYi.Net</p>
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
      <section v-else-if="tokenGate" class="token-gate">
        <h2>输入安装令牌</h2>
        <p>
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
        <p v-if="status?.locked" class="text-danger">
          连续校验失败次数过多，安装入口已临时锁定，请稍后再试。
        </p>
      </section>

      <!-- 安装完成 -->
      <section v-else-if="installed" class="complete-panel">
        <div class="complete-icon">✓</div>
        <h2>安装完成</h2>
        <p class="complete-sub">
          管理员账号
          <strong>{{ status?.adminUserName }}</strong>
          已创建，请使用安装时设置的密码登录。
        </p>

        <div v-if="status?.requiresRestart" class="restart-box">
          <p class="restart-title">还需要重启服务</p>
          <p>{{ status?.restartHint }}</p>
        </div>
        <div v-else-if="status?.restartHint" class="restart-box done">
          <p class="restart-title">无需重启</p>
          <p>{{ status?.restartHint }}</p>
        </div>

        <div class="complete-actions">
          <Button type="primary" size="large" @click="goLogin">前往登录</Button>
          <Button
            size="large"
            :loading="downloading"
            @click="download('report')"
          >
            下载安装报告
          </Button>
        </div>

        <p class="complete-tip">
          安装入口已关闭。对象存储、邮件、消息队列等配置请在登录后到后台设置。
        </p>
      </section>

      <!-- 向导步骤 -->
      <template v-else>
        <ol class="step-bar">
          <li
            v-for="(title, index) in stepTitles"
            :key="title"
            class="step-item"
            :class="stepState(index)"
          >
            <span class="step-index">{{ index + 1 }}</span>
            <span class="step-label">{{ title }}</span>
          </li>
        </ol>

        <div class="step-body">
          <h2 class="step-title">{{ activeStepHint }}</h2>

          <!-- 数据库 -->
          <div v-if="step === 0" class="form-grid">
            <div
              v-if="
                failed &&
                !fieldsLocked &&
                !database.password &&
                !database.sqlitePath
              "
              class="managed-note"
            >
              上次安装未完成，已完成的步骤会自动跳过。出于安全考虑，请重新填写数据库与缓存密码后继续。
            </div>
            <div v-if="managed" class="managed-note">
              当前配置由部署环境管理，向导不会修改连接配置，仅用于展示与初始化。
            </div>
            <template v-else-if="currentConfigAvailable">
              <label class="span-2">
                连接配置来源
                <RadioGroup
                  v-model:value="connectionSource"
                  :options="connectionSourceOptions"
                  button-style="solid"
                  option-type="button"
                />
              </label>
              <div v-if="useCurrentConfig" class="managed-note">
                已检测到部署配置（appsettings.json
                或环境变量）中的数据库与缓存连接，
                无需重新填写密码。若数据库为空，安装将自动建表并写入基础数据；
                现有表若全部属于本系统（服务启动时已自动同步）也会按缺失补齐。
              </div>
              <div v-else class="managed-note subtle-note">
                手工填写时需输入完整的数据库与缓存密码；如需直接使用部署配置，请切换回“使用部署配置中的连接”。
              </div>
            </template>
            <label class="span-2">
              数据库类型
              <RadioGroup
                v-model:value="database.provider"
                :disabled="fieldsLocked"
                :options="providerOptions"
                button-style="solid"
                option-type="button"
              />
            </label>
            <template v-if="database.provider !== 'sqlite'">
              <label>
                主机
                <Input
                  v-model:value="database.host"
                  :disabled="fieldsLocked"
                  size="large"
                />
              </label>
              <label>
                端口
                <Input
                  v-model:value="database.port"
                  :disabled="fieldsLocked"
                  size="large"
                  type="number"
                />
              </label>
              <label>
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
              <label>
                用户名
                <Input
                  v-model:value="database.userName"
                  :disabled="fieldsLocked"
                  size="large"
                />
              </label>
              <label class="span-2">
                密码
                <InputPassword
                  v-model:value="database.password"
                  :disabled="fieldsLocked"
                  placeholder="数据库密码"
                  size="large"
                />
              </label>
            </template>
            <template v-else>
              <label class="span-2">
                数据库文件路径
                <Input
                  v-model:value="database.sqlitePath"
                  :disabled="fieldsLocked"
                  placeholder="例如：D:/ruoyi-data/ruoyi.db"
                  size="large"
                />
              </label>
            </template>
            <Checkbox
              v-model:checked="database.autoCreateDatabase"
              :disabled="fieldsLocked || database.provider === 'oracle'"
              class="span-2"
            >
              {{
                database.provider === 'sqlite'
                  ? '数据库文件不存在时自动创建（自动创建所在目录）'
                  : database.provider === 'oracle'
                    ? 'Oracle 需提前创建用户/Schema，不支持自动创建'
                    : '数据库不存在时自动创建（需要建库权限）'
              }}
            </Checkbox>

            <div v-if="fieldsLocked" class="span-2 test-row">
              <span class="advice">
                直接使用部署配置中的连接；执行安装时会再次校验数据库与缓存可用性。
              </span>
            </div>
            <div v-else class="span-2 test-row">
              <Button :loading="testingDatabase" @click="testDatabase"
                >测试连接</Button
              >
              <span
                v-if="databaseTest"
                class="test-result"
                :class="databaseTest.success ? 'ok' : 'fail'"
              >
                {{ databaseTest.success ? '✓ ' : '✕ '
                }}{{ databaseTest.message }}
                <small v-if="databaseTest.detail"
                  >（{{ databaseTest.detail }}）</small
                >
              </span>
            </div>
            <p
              v-if="
                databaseTest && !databaseTest.success && databaseTest.advice
              "
              class="span-2 advice"
            >
              {{ databaseTest.advice }}
            </p>
          </div>

          <!-- 缓存 -->
          <div v-else-if="step === 1" class="form-grid">
            <div v-if="managed" class="managed-note">
              当前配置由部署环境管理，向导不会修改连接配置。
            </div>
            <div v-else-if="useCurrentConfig" class="managed-note">
              缓存连接同样来自部署配置，执行安装时会自动校验连通性与认证。
            </div>
            <label>
              主机
              <Input
                v-model:value="redis.host"
                :disabled="fieldsLocked"
                size="large"
              />
            </label>
            <label>
              端口
              <Input
                v-model:value="redis.port"
                :disabled="fieldsLocked"
                size="large"
                type="number"
              />
            </label>
            <label>
              密码
              <InputPassword
                v-model:value="redis.password"
                :disabled="fieldsLocked"
                placeholder="没有密码时留空"
                size="large"
              />
            </label>
            <label>
              数据库序号
              <Input
                v-model:value="redis.database"
                :disabled="fieldsLocked"
                size="large"
                type="number"
              />
            </label>

            <div v-if="fieldsLocked" class="span-2 test-row">
              <span class="advice">
                直接使用部署配置中的缓存连接；执行安装时会再次校验。
              </span>
            </div>
            <div v-else class="span-2 test-row">
              <Button :loading="testingRedis" @click="testRedis"
                >测试连接</Button
              >
              <span
                v-if="redisTest"
                class="test-result"
                :class="redisTest.success ? 'ok' : 'fail'"
              >
                {{ redisTest.success ? '✓ ' : '✕ ' }}{{ redisTest.message }}
                <small v-if="redisTest.detail"
                  >（{{ redisTest.detail }}）</small
                >
              </span>
            </div>
            <p
              v-if="redisTest && !redisTest.success && redisTest.advice"
              class="span-2 advice"
            >
              {{ redisTest.advice }}
            </p>
            <p class="span-2 advice">
              缓存是登录会话的强依赖，缓存不可用时系统无法登录。
            </p>
          </div>

          <!-- 管理员 -->
          <div v-else-if="step === 2" class="form-grid">
            <label>
              用户名
              <Input v-model:value="admin.userName" size="large" />
            </label>
            <label>
              昵称
              <Input v-model:value="admin.nickName" size="large" />
            </label>
            <label>
              密码
              <InputPassword
                v-model:value="admin.password"
                placeholder="8-30 位，含字母和数字"
                size="large"
              />
            </label>
            <label>
              确认密码
              <InputPassword
                v-model:value="admin.confirmPassword"
                size="large"
              />
            </label>
            <label class="span-2">
              邮箱（可选）
              <Input
                v-model:value="admin.email"
                placeholder="用于接收系统通知"
                size="large"
              />
            </label>
            <div class="span-2 test-row">
              <Button @click="generatePassword">生成强密码</Button>
              <span class="advice">密码仅在安装时展示一次，请妥善保存。</span>
            </div>
            <p v-if="adminError" class="span-2 advice">{{ adminError }}</p>
          </div>

          <!-- 执行 -->
          <div v-else class="execute-panel">
            <div class="summary">
              <div>
                <span>数据库</span>
                <strong>{{ databaseSummary }}</strong>
              </div>
              <div>
                <span>缓存</span>
                <strong
                  >{{
                    fieldsLocked
                      ? status?.currentConfig?.redisHost
                      : redis.host
                  }}:{{
                    fieldsLocked ? status?.currentConfig?.redisPort : redis.port
                  }}</strong
                >
              </div>
              <div>
                <span>管理员</span>
                <strong>{{ admin.userName }}（{{ admin.nickName }}）</strong>
              </div>
              <div>
                <span>部署形态</span>
                <strong>{{ managed ? '容器/托管部署' : '单机部署' }}</strong>
              </div>
              <div>
                <span>连接配置来源</span>
                <strong>{{
                  fieldsLocked
                    ? '部署配置（appsettings.json / 环境变量）'
                    : '向导填写'
                }}</strong>
              </div>
            </div>

            <div v-if="precheck" class="precheck-list">
              <span
                v-for="item in precheck.items"
                :key="item.key"
                class="precheck-item"
                :class="item.level"
              >
                {{ item.name }}：{{ item.message }}
              </span>
            </div>

            <Checkbox v-model:checked="confirmed" class="confirm-check">
              我已确认以上配置无误
            </Checkbox>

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
                <span v-if="item.elapsedMs" class="progress-time"
                  >{{ item.elapsedMs }} ms</span
                >
              </div>
            </div>

            <div v-if="status?.error" class="error-box">
              <p class="error-title">{{ status.error.message }}</p>
              <p>{{ status.error.advice }}</p>
              <div class="error-actions">
                <Button
                  size="small"
                  :loading="downloading"
                  @click="download('logs')"
                  >下载安装日志</Button
                >
              </div>
            </div>

            <div class="execute-actions">
              <Button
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
              <Button v-if="failed" size="large" @click="goTo(0)"
                >返回修改</Button
              >
            </div>
          </div>
        </div>

        <footer class="install-footer">
          <Button v-if="step > 0 && step < 3" @click="goTo(step - 1)"
            >上一步</Button
          >
          <span v-else />
          <Button
            v-if="step < 2"
            type="primary"
            :disabled="!canNext"
            @click="goTo(step + 1)"
          >
            下一步
          </Button>
          <Button
            v-else-if="step === 2"
            type="primary"
            :disabled="!canNext"
            @click="goTo(3)"
          >
            下一步
          </Button>
        </footer>
      </template>
    </div>
  </div>
</template>

<style scoped>
.install-page {
  min-height: 100vh;
  padding: 48px 16px;
  background:
    radial-gradient(circle at 12% 18%, rgb(59 130 246 / 18%), transparent 42%),
    radial-gradient(circle at 88% 8%, rgb(16 185 129 / 14%), transparent 38%),
    var(--background, #f5f7fb);
}

.install-shell {
  width: min(960px, 100%);
  padding: 36px 40px 28px;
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
  padding-bottom: 22px;
  border-bottom: 1px solid var(--border, #e5e7eb);
}

.install-brand {
  margin: 0 0 6px;
  font-size: 13px;
  font-weight: 600;
  color: var(--primary, #2563eb);
  text-transform: uppercase;
  letter-spacing: 0.14em;
}

.install-title {
  margin: 0;
  font-size: 28px;
  font-weight: 700;
  color: var(--foreground, #0f172a);
}

.install-subtitle {
  max-width: 560px;
  margin: 10px 0 0;
  font-size: 14px;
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
  padding: 80px 0;
  color: var(--muted-foreground, #64748b);
  text-align: center;
}

.token-gate {
  padding: 48px 0 24px;
  text-align: center;
}

.token-gate h2 {
  margin: 0 0 10px;
  font-size: 24px;
}

.token-gate p {
  max-width: 520px;
  margin: 0 auto 22px;
  color: var(--muted-foreground, #64748b);
}

.token-row {
  display: flex;
  gap: 12px;
  max-width: 520px;
  margin: 0 auto;
}

.text-danger {
  color: #dc2626;
}

.complete-panel {
  padding: 56px 0 24px;
  text-align: center;
}

.complete-icon {
  display: grid;
  place-items: center;
  width: 64px;
  height: 64px;
  margin: 0 auto 18px;
  font-size: 30px;
  color: #fff;
  background: #16a34a;
  border-radius: 50%;
}

.complete-panel h2 {
  margin: 0 0 10px;
  font-size: 26px;
}

.complete-sub {
  color: var(--muted-foreground, #64748b);
}

.restart-box {
  max-width: 560px;
  padding: 16px 20px;
  margin: 24px auto;
  text-align: left;
  background: #fff7ed;
  border: 1px solid #fdba74;
  border-radius: 12px;
}

.restart-title {
  margin: 0 0 6px;
  font-weight: 600;
  color: #c2410c;
}

.restart-box.done {
  background: #f0fdf4;
  border-color: #86efac;
}

.restart-box.done .restart-title {
  color: #15803d;
}

.complete-actions {
  display: flex;
  gap: 12px;
  justify-content: center;
  margin: 28px 0 18px;
}

.complete-tip {
  font-size: 13px;
  color: var(--muted-foreground, #64748b);
}

.step-bar {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
  padding: 0;
  margin: 26px 0 8px;
  list-style: none;
}

.step-item {
  display: flex;
  gap: 10px;
  align-items: center;
  padding-bottom: 12px;
  color: var(--muted-foreground, #64748b);
  border-bottom: 3px solid transparent;
}

.step-item.active {
  color: var(--primary, #2563eb);
  border-color: var(--primary, #2563eb);
}

.step-item.success {
  color: #16a34a;
  border-color: #16a34a;
}

.step-item.failed {
  color: #dc2626;
  border-color: #dc2626;
}

.step-index {
  display: grid;
  place-items: center;
  width: 26px;
  height: 26px;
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

.step-label {
  font-size: 14px;
  font-weight: 600;
}

.step-body {
  padding: 24px 0 8px;
}

.step-title {
  margin: 0 0 20px;
  font-size: 20px;
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 18px 24px;
}

.form-grid label {
  display: flex;
  flex-direction: column;
  gap: 8px;
  font-size: 13px;
  font-weight: 600;
  color: var(--foreground, #0f172a);
}

.span-2 {
  grid-column: span 2;
}

.test-row {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
}

.test-result {
  font-size: 13px;
}

.test-result.ok {
  color: #15803d;
}

.test-result.fail {
  color: #b91c1c;
}

.advice {
  margin: 0;
  font-size: 12px;
  line-height: 1.6;
  color: var(--muted-foreground, #64748b);
}

.managed-note {
  grid-column: span 2;
  padding: 12px 16px;
  font-size: 13px;
  line-height: 1.7;
  color: #92400e;
  background: #fffbeb;
  border: 1px solid #fcd34d;
  border-radius: 10px;
}

.managed-note.subtle-note {
  color: var(--muted-foreground, #64748b);
  background: rgb(100 116 139 / 6%);
  border-color: var(--border, #e5e7eb);
}

.execute-panel {
  display: flex;
  flex-direction: column;
  gap: 20px;
}

.summary {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 24px;
  padding: 18px 20px;
  background: rgb(100 116 139 / 6%);
  border-radius: 12px;
}

.summary div {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.summary span {
  font-size: 12px;
  color: var(--muted-foreground, #64748b);
}

.summary strong {
  font-size: 14px;
  word-break: break-all;
}

.confirm-check {
  font-weight: 600;
}

.precheck-list {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.precheck-item {
  padding: 4px 10px;
  font-size: 12px;
  color: var(--muted-foreground, #64748b);
  background: rgb(100 116 139 / 8%);
  border-radius: 999px;
}

.precheck-item.warn {
  color: #92400e;
  background: #fef3c7;
}

.precheck-item.block {
  color: #991b1b;
  background: #fee2e2;
}

.progress-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.progress-item {
  display: flex;
  gap: 10px;
  align-items: center;
  padding: 10px 14px;
  font-size: 13px;
  background: rgb(100 116 139 / 5%);
  border-radius: 10px;
}

.progress-item .dot {
  width: 8px;
  height: 8px;
  background: #cbd5e1;
  border-radius: 50%;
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
  font-weight: 600;
}

.progress-message {
  flex: 1;
  color: var(--muted-foreground, #64748b);
}

.progress-time {
  color: var(--muted-foreground, #94a3b8);
}

.error-box {
  padding: 16px 18px;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 12px;
}

.error-title {
  margin: 0 0 6px;
  font-weight: 600;
  color: #b91c1c;
}

.error-box p {
  margin: 0 0 8px;
  font-size: 13px;
  color: #7f1d1d;
}

.execute-actions {
  display: flex;
  gap: 12px;
}

.install-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-top: 20px;
  margin-top: 8px;
  border-top: 1px solid var(--border, #e5e7eb);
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

@media (max-width: 720px) {
  .install-shell {
    padding: 24px 20px;
  }

  .install-header {
    flex-direction: column;
  }

  .form-grid,
  .summary {
    grid-template-columns: 1fr;
  }

  .span-2 {
    grid-column: span 1;
  }

  .step-bar {
    grid-template-columns: repeat(2, 1fr);
  }
}
</style>
