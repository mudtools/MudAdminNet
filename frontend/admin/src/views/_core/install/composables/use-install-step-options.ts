import type { InstallApi as InstallApiNs } from '@/api/install';

import type { ComputedRef, Ref } from 'vue';

import type { DatabaseProvider } from '../options';

import { computed } from 'vue';

type Translate = (key: string, args?: Record<string, unknown>) => string;

export interface InstallStepOptions {
  activeStepHint: ComputedRef<string>;
  connectionSourceOptions: ComputedRef<
    { label: string; value: 'current' | 'manual' }[]
  >;
  progressPercent: ComputedRef<number>;
  providerOptions: ComputedRef<{ label: string; value: DatabaseProvider }[]>;
  stepCount: number;
  stepDescriptions: ComputedRef<string[]>;
  stepNames: ComputedRef<string[]>;
  stepTitles: ComputedRef<string[]>;
  vectorProviderOptions: ComputedRef<
    {
      disabled: boolean;
      label: string;
      value: InstallApiNs.VectorStoreProvider;
    }[]
  >;
}

/** 步骤文案与提供商选项：只依赖 i18n 与步骤序号，不含表单状态 */
export function useInstallStepOptions(
  t: Translate,
  step: Ref<number>,
  pgVectorSupported: ComputedRef<boolean>,
): InstallStepOptions {
  const providerOptions = computed<
    { label: string; value: DatabaseProvider }[]
  >(() => [
    { label: 'MySQL', value: 'mysql' },
    { label: 'SQL Server', value: 'sqlserver' },
    { label: 'PostgreSQL', value: 'postgresql' },
    { label: 'Oracle', value: 'oracle' },
    { label: t('pages.core.install.database.sqliteProvider'), value: 'sqlite' },
  ]);

  const connectionSourceOptions = computed<
    { label: string; value: 'current' | 'manual' }[]
  >(() => [
    {
      label: t('pages.core.install.database.optionUseCurrent'),
      value: 'current',
    },
    { label: t('pages.core.install.database.optionManual'), value: 'manual' },
  ]);

  const vectorProviderOptions = computed<
    {
      disabled: boolean;
      label: string;
      value: InstallApiNs.VectorStoreProvider;
    }[]
  >(() => [
    {
      label: t('pages.core.install.vector.providerBuiltIn'),
      value: 'BuiltIn',
      disabled: false,
    },
    {
      label: t('pages.core.install.vector.providerPgVector'),
      value: 'PgVector',
      disabled: !pgVectorSupported.value,
    },
    {
      label: t('pages.core.install.vector.providerQdrant'),
      value: 'Qdrant',
      disabled: false,
    },
  ]);

  const stepTitles = computed(() => [
    t('pages.core.install.nav.stepTitleDatabase'),
    t('pages.core.install.nav.stepTitleVector'),
    t('pages.core.install.nav.stepTitleCache'),
    t('pages.core.install.nav.stepTitleAdmin'),
    t('pages.core.install.nav.stepTitleExecute'),
  ]);
  const stepNames = computed(() => [
    t('pages.core.install.nav.stepNameDatabase'),
    t('pages.core.install.nav.stepNameVector'),
    t('pages.core.install.nav.stepNameCache'),
    t('pages.core.install.nav.stepNameAdmin'),
    t('pages.core.install.nav.stepNameExecute'),
  ]);
  // 每步一句话目标：回答"这一步要做什么"，避免用户只看标题猜
  const stepDescriptions = computed(() => [
    t('pages.core.install.nav.stepDescDatabase'),
    t('pages.core.install.nav.stepDescVector'),
    t('pages.core.install.nav.stepDescCache'),
    t('pages.core.install.nav.stepDescAdmin'),
    t('pages.core.install.nav.stepDescExecute'),
  ]);
  const stepCount = stepTitles.value.length;
  const progressPercent = computed(() =>
    Math.round(((step.value + 1) / stepCount) * 100),
  );
  const activeStepHint = computed(() => stepNames.value[step.value] ?? '');

  return {
    activeStepHint,
    connectionSourceOptions,
    progressPercent,
    providerOptions,
    stepCount,
    stepDescriptions,
    stepNames,
    stepTitles,
    vectorProviderOptions,
  };
}
