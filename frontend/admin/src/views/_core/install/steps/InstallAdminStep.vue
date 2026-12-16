<script lang="ts" setup>
import { Button, Input, InputPassword } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallAdminStep' });

const { forms, probes, t, wizard } = useInstallContext();

const admin = forms.admin;
const adminError = wizard.adminError;
const generatePassword = probes.generatePassword;
</script>

<template>
  <section class="step-panel">
    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.admin.accountTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.admin.accountHint') }}
        </p>
      </div>
      <div class="field-grid">
        <label class="field">
          {{ t('pages.core.install.admin.userName') }}
          <Input v-model:value="admin.userName" size="large" />
        </label>
        <label class="field">
          {{ t('pages.core.install.admin.nickName') }}
          <Input v-model:value="admin.nickName" size="large" />
        </label>
      </div>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.admin.passwordTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.admin.passwordHint') }}
        </p>
      </div>
      <div class="field-grid">
        <label class="field">
          {{ t('pages.core.install.admin.password') }}
          <InputPassword
            v-model:value="admin.password"
            :placeholder="t('pages.core.install.admin.passwordPlaceholder')"
            size="large"
          />
        </label>
        <label class="field">
          {{ t('pages.core.install.admin.confirmPassword') }}
          <InputPassword v-model:value="admin.confirmPassword" size="large" />
        </label>
      </div>
      <div class="field-actions">
        <Button @click="generatePassword">
          {{ t('pages.core.install.admin.generatePassword') }}
        </Button>
        <span class="group-hint">
          {{ t('pages.core.install.admin.passwordOnceHint') }}
        </span>
      </div>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.admin.contactTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.admin.contactHint') }}
        </p>
      </div>
      <div class="field-grid">
        <label class="field full">
          {{ t('pages.core.install.admin.email') }}
          <Input
            v-model:value="admin.email"
            :placeholder="t('pages.core.install.admin.emailPlaceholder')"
            size="large"
          />
        </label>
      </div>
    </div>

    <p v-if="adminError" class="inline-error">{{ adminError }}</p>
  </section>
</template>
