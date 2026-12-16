import type { InstallApi as InstallApiNs } from '@/api/install';

export type DatabaseProvider =
  'mysql' | 'oracle' | 'postgresql' | 'sqlite' | 'sqlserver';

export interface DatabaseForm {
  autoCreateDatabase: boolean;
  database: string;
  host: string;
  password: string;
  port: string;
  provider: DatabaseProvider;
  sqlitePath: string;
  userName: string;
}

export interface RedisForm {
  database: string;
  host: string;
  password: string;
  port: string;
}

export type VectorProvider = InstallApiNs.VectorStoreProvider;

export interface VectorStoreForm {
  provider: VectorProvider;
  pgVectorConnectionString: string;
  qdrantApiKey: string;
  qdrantEndpoint: string;
}

export interface AdminForm {
  confirmPassword: string;
  email: string;
  nickName: string;
  password: string;
  userName: string;
}

export interface InstallForms {
  admin: AdminForm;
  database: DatabaseForm;
  redis: RedisForm;
  vectorStore: VectorStoreForm;
}

export type InstallStepKind =
  'admin' | 'database' | 'execute' | 'redis' | 'vector';

export const INSTALL_STEP_KEYS: InstallStepKind[] = [
  'database',
  'vector',
  'redis',
  'admin',
  'execute',
];

export const DATABASE_PROVIDER_LABELS: Record<DatabaseProvider, string> = {
  mysql: 'MySQL',
  oracle: 'Oracle',
  postgresql: 'PostgreSQL',
  sqlite: 'SQLite',
  sqlserver: 'SQL Server',
};

export const DATABASE_PROVIDER_PORTS: Record<DatabaseProvider, number> = {
  mysql: 3306,
  oracle: 1521,
  postgresql: 5432,
  sqlite: 0,
  sqlserver: 1433,
};

// 各数据库默认库名（MySQL 的连字符在 PostgreSQL/Oracle 中不合法）
export const DATABASE_NAME_DEFAULTS: Record<DatabaseProvider, string> = {
  mysql: 'mud-admin-plus',
  oracle: 'MUD_ADMIN_PLUS',
  postgresql: 'mud_admin_plus',
  sqlite: '',
  sqlserver: 'mud-admin-plus',
};

export const VECTOR_PROVIDER_LABELS: Record<VectorProvider, string> = {
  BuiltIn: 'BuiltIn',
  PgVector: 'PgVector',
  Qdrant: 'Qdrant',
};

export const VECTOR_PROVIDER_DESCRIPTION_KEYS: Record<VectorProvider, string> =
  {
    BuiltIn: 'pages.core.install.vector.descBuiltIn',
    PgVector: 'pages.core.install.vector.descPgVector',
    Qdrant: 'pages.core.install.vector.descQdrant',
  };

export const PASSWORD_LETTERS =
  'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz';
export const PASSWORD_DIGITS = '23456789';

type Translate = (key: string, args?: Record<string, unknown>) => string;

function normalizeProvider(value?: string): DatabaseProvider {
  return value && value in DATABASE_PROVIDER_LABELS
    ? (value as DatabaseProvider)
    : 'mysql';
}

/** 提供商切换时同步端口，并处理默认库名（用户已修改过的库名不回退） */
export function applyDatabaseProvider(
  form: DatabaseForm,
  provider: DatabaseProvider,
  previous: DatabaseProvider,
) {
  form.provider = provider;
  form.port = String(DATABASE_PROVIDER_PORTS[provider] || 3306);
  form.autoCreateDatabase = provider !== 'oracle';
  if (!form.database || form.database === DATABASE_NAME_DEFAULTS[previous]) {
    form.database = DATABASE_NAME_DEFAULTS[provider];
  }
}

export function createDefaultForms(t: Translate): InstallForms {
  return {
    admin: {
      confirmPassword: '',
      email: '',
      nickName: t('pages.core.install.admin.nickNameDefault'),
      password: '',
      userName: 'admin',
    },
    database: {
      autoCreateDatabase: true,
      database: DATABASE_NAME_DEFAULTS.mysql,
      host: '127.0.0.1',
      password: '',
      port: String(DATABASE_PROVIDER_PORTS.mysql),
      provider: 'mysql',
      sqlitePath: '',
      userName: '',
    },
    redis: {
      database: '0',
      host: '127.0.0.1',
      password: '',
      port: '6379',
    },
    vectorStore: {
      provider: 'BuiltIn',
      pgVectorConnectionString: '',
      qdrantApiKey: '',
      qdrantEndpoint: '',
    },
  };
}

export function applyConnectionToForms(
  forms: InstallForms,
  connection?: InstallApiNs.InstallConnection,
) {
  if (!connection) {
    return;
  }
  const provider = normalizeProvider(connection.databaseProvider);
  forms.database.provider = provider;
  if (provider === 'sqlite') {
    forms.database.sqlitePath =
      connection.databaseName || forms.database.sqlitePath;
  } else {
    forms.database.host = connection.databaseHost || forms.database.host;
    forms.database.port = String(
      connection.databasePort || forms.database.port,
    );
    forms.database.database =
      connection.databaseName || forms.database.database;
    forms.database.userName =
      connection.databaseUserName || forms.database.userName;
  }
  forms.redis.host = connection.redisHost || forms.redis.host;
  forms.redis.port = String(connection.redisPort || forms.redis.port);
  forms.redis.database = String(
    connection.redisDatabase ?? forms.redis.database,
  );
}
