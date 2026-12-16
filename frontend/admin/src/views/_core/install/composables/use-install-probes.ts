import type { InstallApi as InstallApiNs } from '@/api/install';

import type { Ref } from 'vue';

import type {
  AdminForm,
  DatabaseForm,
  RedisForm,
  VectorStoreForm,
} from '../options';

import { ref } from 'vue';

import {
  testInstallDatabaseApi,
  testInstallRedisApi,
  testInstallVectorApi,
} from '@/api/install';

import { PASSWORD_DIGITS, PASSWORD_LETTERS } from '../options';

type Translate = (key: string, args?: Record<string, unknown>) => string;

export interface InstallProbes {
  databaseTest: Ref<InstallApiNs.InstallTestResult | undefined>;
  generatePassword: () => void;
  redisTest: Ref<InstallApiNs.InstallTestResult | undefined>;
  reset: (kind: 'database' | 'redis' | 'vector') => void;
  testDatabase: (payload: InstallApiNs.DatabaseConfig) => Promise<void>;
  testRedis: (payload: InstallApiNs.RedisConfig) => Promise<void>;
  testVector: (body: {
    database?: InstallApiNs.DatabaseConfig;
    vectorStore?: InstallApiNs.VectorStoreConfig;
  }) => Promise<void>;
  testingDatabase: Ref<boolean>;
  testingRedis: Ref<boolean>;
  testingVector: Ref<boolean>;
  validateAdmin: () => string;
  vectorTest: Ref<InstallApiNs.VectorTestResult | undefined>;
}

/** 连接测试与管理员校验：只持有测试结果与 pending，不加载状态、不轮询 */
export function useInstallProbes(
  forms: {
    admin: AdminForm;
    database: DatabaseForm;
    redis: RedisForm;
    vectorStore: VectorStoreForm;
  },
  t: Translate,
): InstallProbes {
  const databaseTest = ref<InstallApiNs.InstallTestResult>();
  const redisTest = ref<InstallApiNs.InstallTestResult>();
  const vectorTest = ref<InstallApiNs.VectorTestResult>();
  const testingDatabase = ref(false);
  const testingRedis = ref(false);
  const testingVector = ref(false);

  // 参数变化后旧测试结果立即失效，避免用旧结果继续下一步
  let databaseSeq = 0;
  let redisSeq = 0;
  let vectorSeq = 0;

  function reset(kind: 'database' | 'redis' | 'vector') {
    if (kind === 'database') {
      databaseSeq++;
      databaseTest.value = undefined;
    } else if (kind === 'redis') {
      redisSeq++;
      redisTest.value = undefined;
    } else {
      vectorSeq++;
      vectorTest.value = undefined;
    }
  }

  function report(
    result: { message: string; success: boolean },
    successKey: string,
  ) {
    if (result.success) {
      window.message.success(t(successKey));
    } else {
      window.message.warning(result.message);
    }
  }

  async function testDatabase(payload: InstallApiNs.DatabaseConfig) {
    testingDatabase.value = true;
    databaseTest.value = undefined;
    const seq = ++databaseSeq;
    try {
      const result = await testInstallDatabaseApi(payload);
      if (seq !== databaseSeq) {
        return;
      }
      databaseTest.value = result;
      report(result, 'pages.core.install.database.successMessage');
    } catch (error: any) {
      if (seq !== databaseSeq) {
        return;
      }
      databaseTest.value = {
        message: error?.message || t('pages.core.install.database.testFailed'),
        success: false,
      };
    } finally {
      testingDatabase.value = false;
    }
  }

  async function testRedis(payload: InstallApiNs.RedisConfig) {
    testingRedis.value = true;
    redisTest.value = undefined;
    const seq = ++redisSeq;
    try {
      const result = await testInstallRedisApi(payload);
      if (seq !== redisSeq) {
        return;
      }
      redisTest.value = result;
      report(result, 'pages.core.install.cache.successMessage');
    } catch (error: any) {
      if (seq !== redisSeq) {
        return;
      }
      redisTest.value = {
        message: error?.message || t('pages.core.install.cache.testFailed'),
        success: false,
      };
    } finally {
      testingRedis.value = false;
    }
  }

  async function testVector(body: {
    database?: InstallApiNs.DatabaseConfig;
    vectorStore?: InstallApiNs.VectorStoreConfig;
  }) {
    testingVector.value = true;
    vectorTest.value = undefined;
    const seq = ++vectorSeq;
    try {
      const result = await testInstallVectorApi(body);
      if (seq !== vectorSeq) {
        return;
      }
      vectorTest.value = result;
      report(result, 'pages.core.install.vector.successMessage');
    } catch (error: any) {
      if (seq !== vectorSeq) {
        return;
      }
      vectorTest.value = {
        extensionDetected: false,
        message: error?.message || t('pages.core.install.vector.testFailed'),
        provider: forms.vectorStore.provider,
        success: false,
      };
    } finally {
      testingVector.value = false;
    }
  }

  function validateAdmin(): string {
    const admin = forms.admin;
    if (!/^[A-Za-z][A-Za-z0-9_]{3,29}$/.test(admin.userName)) {
      return t('pages.core.install.admin.validation.userName');
    }
    if (!admin.nickName.trim() || admin.nickName.length > 30) {
      return t('pages.core.install.admin.validation.nickName');
    }
    if (admin.password.length < 8 || admin.password.length > 30) {
      return t('pages.core.install.admin.validation.passwordLength');
    }
    if (!/[A-Za-z]/.test(admin.password) || !/\d/.test(admin.password)) {
      return t('pages.core.install.admin.validation.passwordComplexity');
    }
    if (admin.password.toLowerCase() === admin.userName.toLowerCase()) {
      return t('pages.core.install.admin.validation.passwordSameAsUser');
    }
    if (admin.password !== admin.confirmPassword) {
      return t('pages.core.install.admin.validation.passwordMismatch');
    }
    if (admin.email && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(admin.email)) {
      return t('pages.core.install.admin.validation.email');
    }
    return '';
  }

  function generatePassword() {
    const bytes = crypto.getRandomValues(new Uint8Array(14));
    const all = PASSWORD_LETTERS + PASSWORD_DIGITS;
    let password = '';
    for (let index = 0; index < 12; index++) {
      password += all.charAt(Number(bytes[index]) % all.length);
    }
    // 确保同时包含字母与数字
    password =
      PASSWORD_LETTERS.charAt(Number(bytes[12]) % PASSWORD_LETTERS.length) +
      password +
      PASSWORD_DIGITS.charAt(Number(bytes[13]) % PASSWORD_DIGITS.length);
    forms.admin.password = password;
    forms.admin.confirmPassword = password;
    navigator.clipboard?.writeText(password).then(
      () =>
        window.message.success(t('pages.core.install.admin.generatedCopied')),
      () => window.message.success(t('pages.core.install.admin.generated')),
    );
  }

  return {
    databaseTest,
    generatePassword,
    redisTest,
    reset,
    testDatabase,
    testRedis,
    testVector,
    testingDatabase,
    testingRedis,
    testingVector,
    validateAdmin,
    vectorTest,
  };
}
