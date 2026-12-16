<script lang="ts" setup>
import { h } from 'vue';

import { ApiOutlined, ReloadOutlined } from '@antdv-next/icons';
import { Button, Checkbox, Input, InputPassword, RadioGroup } from 'antdv-next';

import { useInstallContext } from '../context';

defineOptions({ name: 'InstallDatabaseStep' });

const { forms, probes, status, t, wizard } = useInstallContext();

const database = forms.database;
const failed = status.failed;
const fieldsLocked = status.fieldsLocked;
const managed = status.managed;
const currentConfigAvailable = status.currentConfigAvailable;
const useCurrentConfig = status.useCurrentConfig;
const connectionSource = status.connectionSource;
const connectionSourceOptions = wizard.connectionSourceOptions;
const providerOptions = wizard.providerOptions;
const databaseTest = probes.databaseTest;
const testingDatabase = probes.testingDatabase;

function runTest() {
  probes.testDatabase(wizard.buildDatabasePayload());
}
</script>

<template>
  <section class="step-panel">
    <div
      v-if="
        failed && !fieldsLocked && !database.password && !database.sqlitePath
      "
      class="notice warn"
    >
      {{ t('pages.core.install.database.resumeNotice') }}
    </div>
    <div v-if="managed" class="notice warn">
      {{ t('pages.core.install.database.managedNotice') }}
    </div>

    <div v-else-if="currentConfigAvailable" class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.database.connectionSourceTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.database.connectionSourceHint') }}
        </p>
      </div>
      <RadioGroup
        v-model:value="connectionSource"
        :options="connectionSourceOptions"
        button-style="solid"
        option-type="button"
      />
      <p v-if="useCurrentConfig" class="notice info">
        {{ t('pages.core.install.database.currentConfigNotice') }}
      </p>
      <p v-else class="notice subtle">
        {{ t('pages.core.install.database.manualNotice') }}
      </p>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.database.typeTitle') }}</h3>
        <p class="group-hint">
          {{ t('pages.core.install.database.typeHint') }}
        </p>
      </div>
      <RadioGroup
        v-model:value="database.provider"
        :disabled="fieldsLocked"
        :options="providerOptions"
        button-style="solid"
        option-type="button"
      />
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.database.connectionInfoTitle') }}</h3>
        <p class="group-hint">
          {{
            fieldsLocked
              ? t('pages.core.install.database.connectionInfoHintLocked')
              : database.provider === 'sqlite'
                ? t('pages.core.install.database.connectionInfoHintSqlite')
                : t('pages.core.install.database.connectionInfoHint')
          }}
        </p>
      </div>

      <div v-if="database.provider !== 'sqlite'" class="field-grid">
        <div class="endpoint-row">
          <label class="field">
            {{ t('pages.core.install.database.host') }}
            <Input
              v-model:value="database.host"
              :disabled="fieldsLocked"
              size="large"
            />
          </label>
          <label class="field">
            {{ t('pages.core.install.database.port') }}
            <Input
              v-model:value="database.port"
              :disabled="fieldsLocked"
              size="large"
              type="number"
            />
          </label>
          <label class="field">
            {{
              database.provider === 'oracle'
                ? t('pages.core.install.database.serviceName')
                : t('pages.core.install.database.databaseName')
            }}
            <Input
              v-model:value="database.database"
              :disabled="fieldsLocked"
              size="large"
            />
          </label>
        </div>
        <label class="field">
          {{ t('pages.core.install.database.userName') }}
          <Input
            v-model:value="database.userName"
            :disabled="fieldsLocked"
            size="large"
          />
        </label>
        <label class="field">
          {{ t('pages.core.install.database.password') }}
          <InputPassword
            v-model:value="database.password"
            :disabled="fieldsLocked"
            :placeholder="
              t('pages.core.install.database.databasePasswordPlaceholder')
            "
            size="large"
          />
        </label>
        <div class="field-check full">
          <Checkbox
            v-model:checked="database.autoCreateDatabase"
            :disabled="fieldsLocked || database.provider === 'oracle'"
          >
            {{
              database.provider === 'oracle'
                ? t('pages.core.install.database.oracleAutoCreateDisabled')
                : t('pages.core.install.database.autoCreateDatabase')
            }}
          </Checkbox>
        </div>
      </div>

      <div v-else class="field-grid">
        <label class="field full">
          {{ t('pages.core.install.database.sqlitePath') }}
          <Input
            v-model:value="database.sqlitePath"
            :disabled="fieldsLocked"
            :placeholder="
              t('pages.core.install.database.sqlitePathPlaceholder')
            "
            size="large"
          />
        </label>
        <div class="field-check full">
          <Checkbox
            v-model:checked="database.autoCreateDatabase"
            :disabled="fieldsLocked"
          >
            {{ t('pages.core.install.database.sqliteAutoCreate') }}
          </Checkbox>
        </div>
      </div>
    </div>

    <div class="field-group">
      <div class="group-head">
        <h3>{{ t('pages.core.install.database.connectivityTitle') }}</h3>
        <p class="group-hint">
          {{
            fieldsLocked
              ? t('pages.core.install.database.connectivityHintLocked')
              : t('pages.core.install.database.connectivityHint')
          }}
        </p>
      </div>
      <div v-if="fieldsLocked" class="notice subtle">
        {{ t('pages.core.install.database.lockedNotice') }}
      </div>
      <template v-else>
        <div class="test-row">
          <Button
            :icon="h(databaseTest ? ReloadOutlined : ApiOutlined)"
            :loading="testingDatabase"
            @click="runTest"
          >
            {{
              databaseTest
                ? t('pages.core.install.database.retest')
                : t('pages.core.install.database.testConnection')
            }}
          </Button>
          <span
            v-if="databaseTest"
            class="test-flag"
            :class="databaseTest.success ? 'ok' : 'fail'"
          >
            {{
              databaseTest.success
                ? t('pages.core.install.database.success')
                : t('pages.core.install.database.failure')
            }}
          </span>
        </div>
        <div
          v-if="databaseTest"
          class="test-card"
          :class="databaseTest.success ? 'ok' : 'fail'"
        >
          <p class="test-card-title">{{ databaseTest.message }}</p>
          <p v-if="databaseTest.detail" class="test-card-detail">
            {{ databaseTest.detail }}
          </p>
          <p
            v-if="!databaseTest.success && databaseTest.advice"
            class="test-card-advice"
          >
            {{
              t('pages.core.install.database.advice', {
                advice: databaseTest.advice,
              })
            }}
          </p>
        </div>
      </template>
    </div>
  </section>
</template>
