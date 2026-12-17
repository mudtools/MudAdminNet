<script lang="ts" setup>
import type { InstallStatusHooks } from './composables/use-install-status';

import { computed, h, onMounted, provide, reactive } from 'vue';
import { useRouter } from 'vue-router';

import {
  ArrowLeftOutlined,
  ArrowRightOutlined,
  PlayCircleOutlined,
  RedoOutlined,
  RollbackOutlined,
} from '@antdv-next/icons';
import { BRAND_NAME } from '@mud/core/branding';
import { useI18n } from '@mud/ui/locales';
import { Button, Checkbox } from 'antdv-next';

import { useInstallProbes } from './composables/use-install-probes';
import { useInstallStatus } from './composables/use-install-status';
import { useInstallWizard } from './composables/use-install-wizard';
import { INSTALL_CONTEXT_KEY } from './context';
import { createDefaultForms } from './options';
import InstallAdminStep from './steps/InstallAdminStep.vue';
import InstallCompletePanel from './steps/InstallCompletePanel.vue';
import InstallDatabaseStep from './steps/InstallDatabaseStep.vue';
import InstallExecuteStep from './steps/InstallExecuteStep.vue';
import InstallRedisStep from './steps/InstallRedisStep.vue';
import InstallTokenPanel from './steps/InstallTokenPanel.vue';
import InstallVectorStep from './steps/InstallVectorStep.vue';

import './index.css';

defineOptions({ name: 'Install' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const router = useRouter();

// 状态 composable 只通过 hooks 回调读写表单，避免与向导 composable 循环初始化
const hooks: InstallStatusHooks = {};
const status = useInstallStatus(hooks, router, t);
const forms = reactive(createDefaultForms(t));
const probes = useInstallProbes(forms, t);
const wizard = useInstallWizard(forms, status, probes, t);

hooks.applyConnection = wizard.applyConnection;
hooks.applyVectorProvider = wizard.applyVectorProvider;
hooks.getDatabaseProvider = () => forms.database.provider;
hooks.jumpToStep = wizard.goTo;

provide(INSTALL_CONTEXT_KEY, { forms, probes, status, t, wizard });

const {
  failed,
  installed,
  installing,
  loading,
  managed,
  status: installStatus,
  tokenGate,
} = status;
const {
  activeStepHint,
  canNext,
  confirmed,
  executing,
  goTo,
  progressPercent,
  startInstall,
  step,
  stepCount,
  stepDescriptions,
  stepTitles,
} = wizard;

const stepComponents = [
  InstallDatabaseStep,
  InstallVectorStep,
  InstallRedisStep,
  InstallAdminStep,
  InstallExecuteStep,
];
const activeStep = computed(
  () => stepComponents[step.value] ?? InstallExecuteStep,
);

function stepState(index: number): string {
  const current = installStatus.value;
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
  await status.loadStatus(true);
  if (!tokenGate.value && !installed.value) {
    await status.loadPrecheck();
    if (installing.value) {
      status.startPolling();
    }
  }
});
</script>

<template>
  <div class="install-page">
    <div class="install-shell">
      <header class="install-header">
        <div class="brand-block">
          <p class="install-brand">{{ BRAND_NAME }}</p>
          <h1 class="install-title">
            {{ t('pages.core.install.header.title') }}
          </h1>
          <p class="install-subtitle">
            {{ t('pages.core.install.header.subtitle') }}
          </p>
        </div>
        <div class="install-meta">
          <span class="mode-chip">{{
            managed
              ? t('pages.core.install.header.modeManaged')
              : t('pages.core.install.header.modeStandalone')
          }}</span>
          <span class="mode-chip subtle"
            >v{{ installStatus?.version || '1.0.0' }}</span
          >
        </div>
      </header>

      <div v-if="loading" class="install-loading">
        {{ t('pages.core.install.header.loading') }}
      </div>

      <InstallTokenPanel v-else-if="tokenGate" />
      <InstallCompletePanel v-else-if="installed" />

      <!-- 向导主体：左侧步骤导航 + 右侧步骤内容 -->
      <div v-else class="wizard">
        <aside
          class="wizard-nav"
          :aria-label="t('pages.core.install.nav.ariaLabel')"
        >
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
            <span class="nav-meta-label">
              {{ t('pages.core.install.nav.progress') }}
            </span>
            <div class="nav-progress">
              <span :style="{ width: `${progressPercent}%` }" />
            </div>
            <span class="nav-meta-value">{{ step + 1 }} / {{ stepCount }}</span>
          </div>
        </aside>

        <div class="wizard-main">
          <div class="wizard-heading">
            <p class="wizard-eyebrow">
              {{
                t('pages.core.install.nav.stepIndicator', {
                  current: step + 1,
                  total: stepCount,
                })
              }}
            </p>
            <h2 class="step-title">{{ activeStepHint }}</h2>
          </div>

          <component :is="activeStep" />

          <!-- 吸底操作栏：位置固定，不随内容长度跳动；执行步骤把"确认"与主按钮放在一起 -->
          <footer class="wizard-actions">
            <p class="actions-meta">
              <span class="actions-step">{{ step + 1 }} / {{ stepCount }}</span>
              <span class="actions-name">{{ stepTitles[step] }}</span>
            </p>
            <div class="actions-buttons">
              <Checkbox
                v-if="step === 4"
                v-model:checked="confirmed"
                class="confirm-check"
              >
                {{ t('pages.core.install.actions.confirmConfig') }}
              </Checkbox>
              <Button
                v-if="step > 0 && step < 4"
                :icon="h(ArrowLeftOutlined)"
                size="large"
                @click="goTo(step - 1)"
              >
                {{ t('pages.core.install.actions.previous') }}
              </Button>
              <Button
                v-if="failed && step === 4"
                :icon="h(RollbackOutlined)"
                size="large"
                @click="goTo(0)"
              >
                {{ t('pages.core.install.actions.backToEdit') }}
              </Button>
              <Button
                v-if="step < 4"
                :disabled="!canNext"
                :icon="h(ArrowRightOutlined)"
                size="large"
                type="primary"
                @click="goTo(step + 1)"
              >
                {{ t('pages.core.install.actions.next') }}
              </Button>
              <Button
                v-else
                :disabled="!confirmed || installing"
                :icon="h(failed ? RedoOutlined : PlayCircleOutlined)"
                :loading="executing || installing"
                size="large"
                type="primary"
                @click="startInstall"
              >
                {{
                  failed
                    ? t('pages.core.install.actions.retryInstall')
                    : installing
                      ? t('pages.core.install.actions.installing')
                      : t('pages.core.install.actions.startInstall')
                }}
              </Button>
            </div>
          </footer>
        </div>
      </div>
    </div>
  </div>
</template>
