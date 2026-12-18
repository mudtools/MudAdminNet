<script lang="ts" setup>
import { h } from 'vue';

import { ApiOutlined, ReloadOutlined } from '@antdv-next/icons';
import { Button, Input, InputPassword, RadioGroup } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallVectorStep' });

const { forms, probes, status, t, wizard } = useInstallContext();

const vectorStore = forms.vectorStore;
const managed = status.managed;
const useCurrentConfig = status.useCurrentConfig;
const vectorFieldsLocked = status.vectorFieldsLocked;
const pgVectorSupported = status.pgVectorSupported;
const providerOptions = wizard.vectorProviderOptions;
const effectiveProvider = wizard.effectiveVectorProvider;
const activeDescription = wizard.activeVectorDescription;
const vectorSummary = wizard.vectorSummary;
const extensionBadge = wizard.vectorExtensionBadge;
const vectorTest = probes.vectorTest;
const testingVector = probes.testingVector;

function runTest() {
  // 复用部署配置时不重发半截连接信息，由服务端直接校验现网设置。
  // 注意 vectorFieldsLocked 是 ComputedRef，脚本内必须取 .value，否则恒为真值导致始终漏发连接信息。
  const locked = vectorFieldsLocked.value;
  probes.testVector({
    database: locked ? undefined : wizard.buildDatabasePayload(),
    vectorStore: locked ? undefined : wizard.buildVectorPayload(),
  });
}
</script>

<template>
  <section class="step-panel">
    <div v-if="managed" class="notice warn">
      {{ t('pages.core.install.vector.managedNotice') }}
    </div>
    <div v-else-if="useCurrentConfig" class="notice info">
      {{ t('pages.core.install.vector.currentConfigNotice') }}
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.vector.title') }}</h3>
        <p class="group-hint">{{ t('pages.core.install.vector.hint') }}</p>
      </div>
      <RadioGroup
        v-model:value="vectorStore.provider"
        :disabled="vectorFieldsLocked"
        :options="providerOptions"
        button-style="solid"
        option-type="button"
      />
      <p class="notice info">{{ activeDescription }}</p>
      <p v-if="!pgVectorSupported && !vectorFieldsLocked" class="notice warn">
        {{ t('pages.core.install.vector.pgUnsupported') }}
      </p>
    </div>

    <div v-if="effectiveProvider === 'PgVector'" class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.vector.pgConnectionTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.vector.pgConnectionHint') }}
        </p>
      </div>
      <label v-if="!vectorFieldsLocked" class="field full">
        {{ t('pages.core.install.vector.pgConnectionLabel') }}
        <Input
          v-model:value="vectorStore.pgVectorConnectionString"
          :placeholder="t('pages.core.install.vector.pgConnectionPlaceholder')"
          size="large"
        />
      </label>
      <div v-else class="notice subtle">
        {{
          t('pages.core.install.vector.lockedValue', {
            provider: vectorSummary,
          })
        }}
      </div>
      <template v-if="!vectorFieldsLocked">
        <div class="test-row">
          <span class="test-flag" :class="extensionBadge.tone">
            {{ extensionBadge.text }}
          </span>
        </div>
        <div class="notice subtle vector-guide">
          <p class="notice-title">
            {{ t('pages.core.install.vector.pgGuideTitle') }}
          </p>
          <p>{{ t('pages.core.install.vector.pgGuideSql') }}</p>
          <p>{{ t('pages.core.install.vector.pgGuidePermission') }}</p>
          <p>{{ t('pages.core.install.vector.pgGuideTemplate') }}</p>
          <p>{{ t('pages.core.install.vector.pgGuideImpact') }}</p>
        </div>
      </template>
    </div>

    <div v-else-if="effectiveProvider === 'Qdrant'" class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.vector.qdrantTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.vector.qdrantHint') }}
        </p>
      </div>
      <div v-if="vectorFieldsLocked" class="notice subtle">
        {{
          t('pages.core.install.vector.lockedValue', {
            provider: vectorSummary,
          })
        }}
      </div>
      <template v-else>
        <div class="field-grid">
          <label class="field full">
            {{ t('pages.core.install.vector.qdrantEndpoint') }}
            <Input
              v-model:value="vectorStore.qdrantEndpoint"
              :placeholder="
                t('pages.core.install.vector.qdrantEndpointPlaceholder')
              "
              size="large"
            />
          </label>
          <label class="field full">
            {{ t('pages.core.install.vector.qdrantApiKey') }}
            <InputPassword
              v-model:value="vectorStore.qdrantApiKey"
              :placeholder="
                t('pages.core.install.vector.qdrantApiKeyPlaceholder')
              "
              size="large"
            />
          </label>
        </div>
      </template>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.vector.connectivityTitle') }}</h3>
        <p class="group-hint">
          {{
            vectorFieldsLocked
              ? t('pages.core.install.vector.connectivityHintLocked')
              : t('pages.core.install.vector.connectivityHint')
          }}
        </p>
      </div>
      <template v-if="!vectorFieldsLocked">
        <div class="test-row">
          <Button
            :icon="h(vectorTest ? ReloadOutlined : ApiOutlined)"
            :loading="testingVector"
            @click="runTest"
          >
            {{
              vectorTest
                ? t('pages.core.install.vector.retest')
                : t('pages.core.install.vector.testConnection')
            }}
          </Button>
          <span
            v-if="vectorTest"
            class="test-flag"
            :class="vectorTest.success ? 'ok' : 'fail'"
          >
            {{
              vectorTest.success
                ? t('pages.core.install.vector.success')
                : t('pages.core.install.vector.failure')
            }}
          </span>
        </div>
        <div
          v-if="vectorTest"
          class="test-card"
          :class="vectorTest.success ? 'ok' : 'fail'"
        >
          <p class="test-card-title">{{ vectorTest.message }}</p>
          <p v-if="vectorTest.detail" class="test-card-detail">
            {{ vectorTest.detail }}
          </p>
          <p
            v-if="!vectorTest.success && vectorTest.advice"
            class="test-card-advice"
          >
            {{
              t('pages.core.install.vector.advice', {
                advice: vectorTest.advice,
              })
            }}
          </p>
        </div>
      </template>
      <div v-else class="notice subtle">
        {{ t('pages.core.install.vector.lockedNotice') }}
      </div>
    </div>
  </section>
</template>
