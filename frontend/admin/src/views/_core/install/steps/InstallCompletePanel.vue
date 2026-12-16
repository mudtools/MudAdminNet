<script lang="ts" setup>
import { h } from 'vue';

import { DownloadOutlined, LoginOutlined } from '@antdv-next/icons';
import { Button } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallCompletePanel' });

const { status, t } = useInstallContext();

const currentStatus = status.status;
const requiresRestart = status.requiresRestart;
const downloading = status.downloading;
const download = status.download;
const goLogin = status.goLogin;
</script>

<template>
  <section class="center-panel">
    <div class="panel-icon success">✓</div>
    <h2 class="center-title">{{ t('pages.core.install.complete.title') }}</h2>
    <p class="center-tip">
      {{ t('pages.core.install.complete.adminCreatedPrefix') }}
      <strong>{{ currentStatus?.adminUserName }}</strong>
      {{ t('pages.core.install.complete.adminCreatedSuffix') }}
    </p>

    <div v-if="requiresRestart" class="notice warn center-notice">
      <p class="notice-title">
        {{ t('pages.core.install.complete.restartRequiredTitle') }}
      </p>
      <p class="notice-body">{{ currentStatus?.restartHint }}</p>
    </div>
    <div
      v-else-if="currentStatus?.restartHint"
      class="notice success center-notice"
    >
      <p class="notice-title">
        {{ t('pages.core.install.complete.restartNotRequiredTitle') }}
      </p>
      <p class="notice-body">{{ currentStatus?.restartHint }}</p>
    </div>

    <div
      v-if="currentStatus?.secretsProvisioned"
      class="notice info center-notice"
    >
      <p class="notice-title">
        {{ t('pages.core.install.complete.secretTitle') }}
      </p>
      <p class="notice-body">
        {{ t('pages.core.install.complete.secretBody') }}
      </p>
    </div>

    <p class="center-tip small">
      {{ t('pages.core.install.complete.demoDataLabel') }}
      {{
        currentStatus?.demoData
          ? t('pages.core.install.complete.demoDataWritten')
          : t('pages.core.install.complete.demoDataNotWritten')
      }}
    </p>

    <p v-if="currentStatus?.vectorStoreProvider" class="center-tip small">
      {{ t('pages.core.install.complete.vectorLabel') }}
      <strong>{{ currentStatus.vectorStoreProvider }}</strong>
    </p>
    <p v-if="currentStatus?.vectorStoreProvider" class="center-tip small">
      {{ t('pages.core.install.complete.vectorRebuildHint') }}
    </p>

    <div class="complete-actions">
      <Button
        :icon="h(LoginOutlined)"
        size="large"
        type="primary"
        @click="goLogin"
      >
        {{ t('pages.core.install.complete.goLogin') }}
      </Button>
      <Button
        :icon="h(DownloadOutlined)"
        size="large"
        :loading="downloading"
        @click="download('report')"
      >
        {{ t('pages.core.install.complete.downloadReport') }}
      </Button>
    </div>

    <p class="center-tip small">
      {{ t('pages.core.install.complete.entryClosed') }}
    </p>
  </section>
</template>
