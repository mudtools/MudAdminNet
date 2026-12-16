<script lang="ts" setup>
import { Button, Input } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallTokenPanel' });

const { status, t } = useInstallContext();

const tokenInput = status.tokenInput;
const tokenChecking = status.tokenChecking;
const submitToken = status.submitToken;
const currentStatus = status.status;
</script>

<template>
  <section class="center-panel">
    <div class="panel-icon info">
      {{ t('pages.core.install.token.iconLabel') }}
    </div>
    <h2 class="center-title">{{ t('pages.core.install.token.title') }}</h2>
    <p class="center-tip">{{ t('pages.core.install.token.tip') }}</p>
    <div class="token-row">
      <Input
        v-model:value="tokenInput"
        :disabled="tokenChecking"
        :placeholder="t('pages.core.install.token.placeholder')"
        size="large"
        @press-enter="submitToken"
      />
      <Button
        type="primary"
        size="large"
        :loading="tokenChecking"
        @click="submitToken"
      >
        {{ t('pages.core.install.token.submit') }}
      </Button>
    </div>
    <p v-if="currentStatus?.locked" class="inline-error">
      {{ t('pages.core.install.token.locked') }}
    </p>
  </section>
</template>
