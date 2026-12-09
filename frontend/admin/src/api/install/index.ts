import { appConfig } from '@/hooks';
import { runtime } from '@/runtime';

const { apiURL } = appConfig;

/** 安装令牌本地存储键（仅保存在当前浏览器会话） */
const TOKEN_STORAGE_KEY = 'MUDADMIN_INSTALL_TOKEN';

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
    databaseProvider?: string;
    databaseUserName?: string;
    redisDatabase?: number;
    redisHost?: string;
    redisPort?: number;
  }

  export interface InstallStatus {
    adminUserName?: string;
    completedAt?: string;
    configWritable: boolean;
    /** 部署配置中已存在可用的数据库与缓存连接（可跳过手工填写） */
    currentConfigAvailable: boolean;
    currentConfig?: InstallConnection;
    error?: InstallError;
    locked: boolean;
    lockedUntil?: string;
    mode: 'managed' | 'single';
    requiresRestart: boolean;
    restartHint?: string;
    /** 本次安装是否写入了演示数据 */
    demoData?: boolean;
    /** 本次安装是否自动生成了部署密钥（提示备份 appsettings.Install.json） */
    secretsProvisioned?: boolean;
    /** 本次安装生效的向量存储提供程序（BuiltIn / PgVector / Qdrant） */
    vectorStoreProvider?: VectorStoreProvider;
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
    serverTime: string;
    tokenRequired: boolean;
    tokenVerified: boolean;
  }

  export interface DatabaseConfig {
    autoCreateDatabase: boolean;
    /** 数据库类型：mysql / sqlserver / postgresql / oracle / sqlite；SQLite 时 database 为文件绝对路径 */
    database: string;
    host: string;
    password: string;
    port: number;
    provider: 'mysql' | 'oracle' | 'postgresql' | 'sqlite' | 'sqlserver';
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

  /** 向量存储提供程序 */
  export type VectorStoreProvider = 'BuiltIn' | 'PgVector' | 'Qdrant';

  export interface VectorStoreConfig {
    /** 缺省 BuiltIn；PgVector 需 PostgreSQL 主库且目标库已装扩展 */
    provider: VectorStoreProvider;
    /** PgVector 连接串；留空时按第 1 步主库派生（同库） */
    pgVectorConnectionString?: string;
    /** Qdrant 服务地址（http/https 绝对地址） */
    qdrantEndpoint?: string;
    /** Qdrant API Key（可空，仅用于连接与写入部署配置） */
    qdrantApiKey?: string;
  }

  export interface VectorTestResult {
    advice?: string;
    detail?: string;
    extensionDetected: boolean;
    extensionVersion?: string;
    message: string;
    provider: VectorStoreProvider;
    success: boolean;
  }

  export interface ExecuteParams {
    admin: AdminConfig;
    confirm: boolean;
    database: DatabaseConfig;
    /** 向量存储配置（可空，缺省 BuiltIn） */
    vectorStore?: VectorStoreConfig;
    redis: RedisConfig;
    /** 使用部署配置中已有的连接（忽略 database / redis），数据库为空时直接初始化 */
    useCurrentConfig?: boolean;
    /** 同时写入演示数据（默认 false；生产安装不应带演示账号与示例业务数据） */
    demoData?: boolean;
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

/** 读取安装状态（携带已保存令牌，安装完成后无需令牌） */
export function getInstallStatusApi() {
  return runtime.http.get<InstallApi.InstallStatus>('/install/status', {
    errorMessageMode: 'none',
    headers: tokenHeaders(),
  });
}

/** 环境预检（需要令牌或本机访问） */
export function precheckInstallApi(token = getInstallToken()) {
  return runtime.http.get<InstallApi.PrecheckResult>('/install/precheck', {
    errorMessageMode: 'none',
    headers: tokenHeaders(token),
  });
}

/** 校验并保存安装令牌 */
export async function verifyInstallTokenApi(token: string) {
  await runtime.http.post<void>(
    '/install/token/verify',
    { token },
    { errorMessageMode: 'none', headers: tokenHeaders(token) },
  );
  setInstallToken(token);
}

/** 测试数据库连接 */
export function testInstallDatabaseApi(database: InstallApi.DatabaseConfig) {
  return runtime.http.post<InstallApi.InstallTestResult>(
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
  return runtime.http.post<InstallApi.InstallTestResult>(
    '/install/redis/test',
    redis,
    {
      errorMessageMode: 'none',
      headers: tokenHeaders(),
      timeout: 30_000,
    },
  );
}

/**
 * 测试向量存储：PgVector 检测目标库扩展（只读，不安装），Qdrant 走就绪探针。
 * database 可空——托管部署下回退到部署配置中的主库连接。
 */
export function testInstallVectorApi(body: {
  database?: InstallApi.DatabaseConfig;
  vectorStore?: InstallApi.VectorStoreConfig;
}) {
  return runtime.http.post<InstallApi.VectorTestResult>(
    '/install/vector/test',
    body,
    {
      errorMessageMode: 'none',
      headers: tokenHeaders(),
      timeout: 30_000,
    },
  );
}

/** 启动安装（后台执行，返回当前进度） */
export function executeInstallApi(params: InstallApi.ExecuteParams) {
  return runtime.http.post<InstallApi.InstallStatus>(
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

  const contentType = response.headers.get('content-type') || '';
  const text = await response.text();
  // 业务错误也以 HTTP 200 + JSON 包装返回，需要与真正的报告内容区分
  if (contentType.includes('application/json')) {
    try {
      const payload = JSON.parse(text) as { code?: number; msg?: string };
      if (typeof payload?.code === 'number' && payload.code !== 200) {
        throw new Error(payload.msg || '下载失败，请稍后重试');
      }
    } catch (error) {
      if (error instanceof SyntaxError) {
        // 非包装结构（例如报告本身）按文件内容处理
      } else {
        throw error;
      }
    }
  }

  const blob = new Blob([text], {
    type: contentType || 'application/octet-stream',
  });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = kind === 'report' ? '安装报告.json' : '安装日志.log';
  document.body.append(link);
  link.click();
  link.remove();
  // 延迟释放，避免部分浏览器在下载开始前失效
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
