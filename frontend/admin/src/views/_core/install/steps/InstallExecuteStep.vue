<script lang="ts" setup>
import { h } from 'vue';

import { DownloadOutlined } from '@antdv-next/icons';
import { Button, Checkbox } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallExecuteStep' });

const { forms, status, t, wizard } = useInstallContext();

const currentStatus = status.status;
const precheck = status.precheck;
const downloading = status.downloading;
const download = status.download;
const databaseSummary = wizard.databaseSummary;
const vectorSummary = wizard.vectorSummary;
const managed = status.managed;
const fieldsLocked = status.fieldsLocked;
const demoData = wizard.demoData;
const admin = forms.admin;
const redis = forms.redis;
</script>

<template>
  <section class="step-panel">
    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.execute.summaryTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.execute.summaryHint') }}
        </p>
      </div>
      <div class="summary-grid">
        <div class="summary-item">
          <span>{{ t('pages.core.install.execute.summaryDatabase') }}</span>
          <strong>{{ databaseSummary }}</strong>
        </div>
        <div class="summary-item">
          <span>{{ t('pages.core.install.execute.summaryVector') }}</span>
          <strong>{{ vectorSummary }}</strong>
        </div>
        <div class="summary-item">
          <span>{{ t('pages.core.install.execute.summaryCache') }}</span>
          <strong
            >{{
              fieldsLocked
                ? currentStatus?.currentConfig?.redisHost
                : redis.host
            }}:{{
              fieldsLocked
                ? currentStatus?.currentConfig?.redisPort
                : redis.port
            }}</strong
          >
        </div>
        <div class="summary-item">
          <span>{{ t('pages.core.install.execute.summaryAdmin') }}</span>
          <strong>{{ admin.userName }}（{{ admin.nickName }}）</strong>
        </div>
        <div class="summary-item">
          <span>{{ t('pages.core.install.execute.summaryProfile') }}</span>
          <strong>{{
            managed
              ? t('pages.core.install.execute.managedProfile')
              : t('pages.core.install.execute.standaloneProfile')
          }}</strong>
        </div>
        <div class="summary-item full">
          <span>{{
            t('pages.core.install.execute.summaryConnectionSource')
          }}</span>
          <strong>{{
            fieldsLocked
              ? t('pages.core.install.execute.deployConfigSource')
              : t('pages.core.install.execute.wizardSource')
          }}</strong>
        </div>
      </div>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.execute.demoDataTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.execute.demoDataHint') }}
        </p>
      </div>
      <Checkbox v-model:checked="demoData">
        {{ t('pages.core.install.execute.demoDataCheckbox') }}
      </Checkbox>
    </div>

    <div v-if="precheck" class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.execute.precheckTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.execute.precheckHint') }}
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
        <h3>{{ t('pages.core.install.execute.progressTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.execute.progressHint') }}
        </p>
      </div>
      <div class="progress-list">
        <div
          v-for="item in currentStatus?.steps || []"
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

    <div v-if="currentStatus?.error" class="error-box">
      <p class="error-title">{{ currentStatus.error.message }}</p>
      <p class="error-advice">{{ currentStatus.error.advice }}</p>
      <div class="error-actions">
        <Button
          :icon="h(DownloadOutlined)"
          size="small"
          :loading="downloading"
          @click="download('logs')"
        >
          {{ t('pages.core.install.execute.downloadLogs') }}
        </Button>
      </div>
    </div>
  </section>
</template>
