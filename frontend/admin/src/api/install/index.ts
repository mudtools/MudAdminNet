import { useAppConfig } from '@/hooks';
import { alovaInstance } from '@/utils/http';

const { apiURL } = useAppConfig(import.meta.env, import.meta.env.PROD);

/** 安装令牌本地存储键（仅保存在当前浏览器会话） */
const TOKEN_STORAGE_KEY = 'RUOYI_INSTALL_TOKEN';

export namespace InstallApi {
  export type InstallStatusValue =
    'failed' | 'installed' | 'installing' | 'notInstalled';

  export interface InstallStep {
    elapsedMs?: number;
    key: string;
    message?: string;
    name: string;
    status: 'failed' | 'pending' | 'running' | 'success';
  }

  export interface InstallError {
    advice: string;
    category: string;
    message: string;
    stepKey: string;
  }

  export interface InstallConnection {
    databaseHost?: string;
    databaseName?: string;
    databasePort?: number;
    databaseUserName?: string;
    redisDatabase?: number;
    redisHost?: string;
    redisPort?: number;
  }

  export interface InstallStatus {
    adminUserName?: string;
    completedAt?: string;
    configWritable: boolean;
    currentConfig?: InstallConnection;
    error?: InstallError;
    locked: boolean;
    lockedUntil?: string;
    mode: 'managed' | 'single';
    requiresRestart: boolean;
    restartHint?: string;
    startedAt?: string;
    status: InstallStatusValue;
    steps: InstallStep[];
    tokenRequired: boolean;
    tokenVerified: boolean;
    version?: string;
  }

  export interface InstallTestResult {
    advice?: string;
    detail?: string;
    message: string;
    success: boolean;
  }

  export interface PrecheckItem {
    key: string;
    level: 'block' | 'pass' | 'warn';
    message: string;
    name: string;
  }

  export interface PrecheckResult {
    configWritable: boolean;
    items: PrecheckItem[];
    mode: 'managed' | 'single';
    tokenRequired: boolean;
    tokenVerified: boolean;
  }

  export interface DatabaseConfig {
    autoCreateDatabase: boolean;
    database: string;
    host: string;
    password: string;
    port: number;
    userName: string;
  }

  export interface RedisConfig {
    database: number;
    host: string;
    password: string;
    port: number;
  }

  export interface AdminConfig {
    email?: string;
    nickName: string;
    password: string;
    userName: string;
  }

  export interface ExecuteParams {
    admin: AdminConfig;
    confirm: boolean;
    database: DatabaseConfig;
    redis: RedisConfig;
  }
}

export function getInstallToken(): string {
  return sessionStorage.getItem(TOKEN_STORAGE_KEY) || '';
}

export function setInstallToken(token: string) {
  sessionStorage.setItem(TOKEN_STORAGE_KEY, token);
}

export function clearInstallToken() {
  sessionStorage.removeItem(TOKEN_STORAGE_KEY);
}

function tokenHeaders(token = getInstallToken()): Record<string, string> {
  return token ? { 'X-Install-Token': token } : {};
}

/** 读取安装状态（不需要令牌） */
export function getInstallStatusApi() {
  return alovaInstance.get<InstallApi.InstallStatus>('/install/status', {
    errorMessageMode: 'none',
  });
}

/** 环境预检（需要令牌或本机访问） */
export function precheckInstallApi(token = getInstallToken()) {
  return alovaInstance.get<InstallApi.PrecheckResult>('/install/precheck', {
    errorMessageMode: 'none',
    headers: tokenHeaders(token),
  });
}

/** 校验并保存安装令牌 */
export async function verifyInstallTokenApi(token: string) {
  await alovaInstance.post<void>(
    '/install/token/verify',
    { token },
    { errorMessageMode: 'none', headers: tokenHeaders(token) },
  );
  setInstallToken(token);
}

/** 测试数据库连接 */
export function testInstallDatabaseApi(database: InstallApi.DatabaseConfig) {
  return alovaInstance.post<InstallApi.InstallTestResult>(
    '/install/database/test',
    database,
    {
      errorMessageMode: 'none',
      headers: tokenHeaders(),
      timeout: 30_000,
    },
  );
}

/** 测试缓存连接 */
export function testInstallRedisApi(redis: InstallApi.RedisConfig) {
  return alovaInstance.post<InstallApi.InstallTestResult>(
    '/install/redis/test',
    redis,
    {
      errorMessageMode: 'none',
      headers: tokenHeaders(),
      timeout: 30_000,
    },
  );
}

/** 启动安装（后台执行，返回当前进度） */
export function executeInstallApi(params: InstallApi.ExecuteParams) {
  return alovaInstance.post<InstallApi.InstallStatus>(
    '/install/execute',
    params,
    {
      errorMessageMode: 'none',
      headers: tokenHeaders(),
      timeout: 30_000,
    },
  );
}

/** 下载安装报告或日志（内容脱敏） */
export async function downloadInstallFile(kind: 'logs' | 'report') {
  const response = await fetch(`${apiURL}/install/${kind}`, {
    headers: {
      ...tokenHeaders(),
    },
  });
  if (!response.ok) {
    throw new Error('下载失败，请稍后重试');
  }

  const blob = await response.blob();
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = kind === 'report' ? '安装报告.json' : '安装日志.log';
  link.click();
  URL.revokeObjectURL(url);
}
