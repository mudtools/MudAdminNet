<script lang="ts" setup>
import { h } from 'vue';

import { ApiOutlined, ReloadOutlined } from '@antdv-next/icons';
import { Button, Input, InputPassword } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallRedisStep' });

const { forms, probes, status, t, wizard } = useInstallContext();

const redis = forms.redis;
const managed = status.managed;
const useCurrentConfig = status.useCurrentConfig;
const fieldsLocked = status.fieldsLocked;
const redisTest = probes.redisTest;
const testingRedis = probes.testingRedis;

function runTest() {
  probes.testRedis(wizard.buildRedisPayload());
}
</script>

<template>
  <section class="step-panel">
    <div v-if="managed" class="notice warn">
      {{ t('pages.core.install.cache.managedNotice') }}
    </div>
    <div v-else-if="useCurrentConfig" class="notice info">
      {{ t('pages.core.install.cache.currentConfigNotice') }}
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.cache.title') }}</h3>
        <p class="group-hint">{{ t('pages.core.install.cache.hint') }}</p>
      </div>
      <div class="field-grid">
        <div class="endpoint-row">
          <label class="field">
            {{ t('pages.core.install.cache.host') }}
            <Input
              v-model:value="redis.host"
              :disabled="fieldsLocked"
              size="large"
            />
          </label>
          <label class="field">
            {{ t('pages.core.install.cache.port') }}
            <Input
              v-model:value="redis.port"
              :disabled="fieldsLocked"
              size="large"
              type="number"
            />
          </label>
          <label class="field">
            {{ t('pages.core.install.cache.dbIndex') }}
            <Input
              v-model:value="redis.database"
              :disabled="fieldsLocked"
              size="large"
              type="number"
            />
          </label>
        </div>
        <label class="field full">
          {{ t('pages.core.install.cache.password') }}
          <InputPassword
            v-model:value="redis.password"
            :disabled="fieldsLocked"
            :placeholder="t('pages.core.install.cache.passwordPlaceholder')"
            size="large"
          />
        </label>
      </div>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.cache.connectivityTitle') }}</h3>
        <p class="group-hint">
          {{
            fieldsLocked
              ? t('pages.core.install.cache.connectivityHintLocked')
              : t('pages.core.install.cache.connectivityHint')
          }}
        </p>
      </div>
      <div v-if="fieldsLocked" class="notice subtle">
        {{ t('pages.core.install.cache.lockedNotice') }}
      </div>
      <template v-else>
        <div class="test-row">
          <Button
            :icon="h(redisTest ? ReloadOutlined : ApiOutlined)"
            :loading="testingRedis"
            @click="runTest"
          >
            {{
              redisTest
                ? t('pages.core.install.cache.retest')
                : t('pages.core.install.cache.testConnection')
            }}
          </Button>
          <span
            v-if="redisTest"
            class="test-flag"
            :class="redisTest.success ? 'ok' : 'fail'"
          >
            {{
              redisTest.success
                ? t('pages.core.install.cache.success')
                : t('pages.core.install.cache.failure')
            }}
          </span>
        </div>
        <div
          v-if="redisTest"
          class="test-card"
          :class="redisTest.success ? 'ok' : 'fail'"
        >
          <p class="test-card-title">{{ redisTest.message }}</p>
          <p v-if="redisTest.detail" class="test-card-detail">
            {{ redisTest.detail }}
          </p>
          <p
            v-if="!redisTest.success && redisTest.advice"
            class="test-card-advice"
          >
            {{
              t('pages.core.install.cache.advice', {
                advice: redisTest.advice,
              })
            }}
          </p>
        </div>
      </template>
    </div>
  </section>
</template>
