<script setup lang="ts">
import type { AiMcpServerProbeResult } from '@/api/ai/mcp-server/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { AiMcpHeaderRow, AiMcpServerFormValues } from './model';

import { computed, ref, watch } from 'vue';

import {
  aiMcpServerAdd,
  aiMcpServerInfo,
  aiMcpServerProbe,
  aiMcpServerUpdate,
} from '@/api/ai/mcp-server';
import { useVbenDrawer } from '@/components';
import {
  FormInput,
  FormInputPassword,
  FormTextArea,
} from '@/components/global/form';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Checkbox,
  Divider,
  Form,
  FormItem,
  RadioGroup,
  Tag,
} from 'antdv-next';

import {
  buildAiMcpProbePayload,
  buildAiMcpServerPayload,
  createAiMcpServerFormValues,
  MAX_MCP_HEADERS,
  MCP_STATUS_OPTIONS,
  normalizeAiMcpHeaderRows,
  toAiMcpServerFormValues,
  translateAiMcpError,
  validateAiMcpEndpoint,
} from './model';
import { formatMcpProbeResult } from './test-result';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

type FormData = AiMcpServerFormValues;

const isUpdate = ref(false);
const testing = ref(false);
const probeResult = ref<AiMcpServerProbeResult>();
const formData = ref<FormData>(createAiMcpServerFormValues());
const formInstance = ref<FormInstance>();

const title = computed(() =>
  isUpdate.value
    ? t('pages.ai.mcpServer.editTitle')
    : t('pages.ai.mcpServer.addTitle'),
);
const statusOptions = computed(() =>
  MCP_STATUS_OPTIONS.map((option) => ({
    ...option,
    label: t(option.label),
  })),
);
const headerEditorDisabled = computed(() => formData.value.clearHeaders);
const testDisabled = computed(
  () => testing.value || !formData.value.endpoint.trim(),
);
const probeResultText = computed(() =>
  probeResult.value ? formatMcpProbeResult(probeResult.value, t) : '',
);

const formRules = ref<AntdFormRules<FormData>>({
  name: [
    { required: true, message: t('pages.ai.mcpServer.nameRequired') },
    { max: 50, message: t('pages.ai.mcpServer.nameMaxLength') },
    {
      validator: async (_rule, value: string) => {
        if (!value || /^[a-z0-9][a-z0-9_-]*$/.test(value)) {
          return;
        }
        throw new Error(t('pages.ai.mcpServer.namePattern'));
      },
    },
  ],
  endpoint: [
    { required: true, message: t('pages.ai.mcpServer.endpointRequired') },
    {
      validator: async (_rule, value: string) => {
        const key = validateAiMcpEndpoint(value ?? '');
        if (key) {
          throw new Error(t(key));
        }
      },
    },
  ],
  status: [{ required: true, message: t('pages.ai.mcpServer.statusRequired') }],
  headerRows: [
    {
      validator: async (_rule, value: AiMcpHeaderRow[]) => {
        const rows = value ?? [];
        if (
          formData.value.clearHeaders &&
          rows.some((row) => row.key.trim() || row.value)
        ) {
          throw new Error(t('pages.ai.mcpServer.headerConflict'));
        }
        try {
          normalizeAiMcpHeaderRows(rows);
        } catch (error) {
          throw new Error(translateAiMcpError(error, t), { cause: error });
        }
      },
    },
  ],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

watch(
  () =>
    JSON.stringify({
      endpoint: formData.value.endpoint,
      headerRows: formData.value.headerRows,
      clearHeaders: formData.value.clearHeaders,
    }),
  () => {
    if (formData.value.clearHeaders) {
      formData.value.headerRows = [];
    }
    probeResult.value = undefined;
  },
);

function addHeaderRow() {
  if (formData.value.headerRows.length >= MAX_MCP_HEADERS) {
    window.message.warning(
      t('pages.ai.mcpServer.headersLimitHint', { max: MAX_MCP_HEADERS }),
    );
    return;
  }
  formData.value.headerRows.push({ key: '', value: '' });
}

function removeHeaderRow(index: number) {
  formData.value.headerRows.splice(index, 1);
}

async function handleTest() {
  testing.value = true;
  try {
    const endpointErrorKey = validateAiMcpEndpoint(formData.value.endpoint);
    if (endpointErrorKey) {
      window.message.error(t(endpointErrorKey));
      return;
    }
    const result = await aiMcpServerProbe(
      buildAiMcpProbePayload(formData.value),
    );
    probeResult.value = result;
  } catch (error) {
    window.message.error(
      translateAiMcpError(error, t) ||
        t('pages.ai.mcpServer.probeRequestFailed'),
    );
  } finally {
    testing.value = false;
  }
}

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);
    formData.value = createAiMcpServerFormValues();
    probeResult.value = undefined;
    const { id } = drawerApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    try {
      if (isUpdate.value && id !== undefined) {
        const detail = await aiMcpServerInfo(id);
        if (!detail) {
          throw new Error(t('pages.ai.mcpServer.serverNotFound'));
        }
        formData.value = toAiMcpServerFormValues(detail);
      }
      await markInitialized();
    } finally {
      drawerApi.drawerLoading(false);
    }
    return null;
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    await formInstance.value?.validate();
    const payload = buildAiMcpServerPayload(formData.value);
    await (isUpdate.value
      ? aiMcpServerUpdate(payload)
      : aiMcpServerAdd(payload));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch {
    // 表单校验与业务异常由对应组件提示，避免记录包含请求头明文的请求体。
    // i18n-ignore：日志按项目约定使用中文
    console.error('保存 MCP 服务失败');
  } finally {
    drawerApi.lock(false);
  }
}

function handleClosed() {
  formData.value = createAiMcpServerFormValues();
  formInstance.value?.resetFields();
  probeResult.value = undefined;
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :size="760" :title="title">
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <Divider>{{ $t('pages.ai.mcpServer.basicInfo') }}</Divider>
      <FormItem
        :label="$t('pages.ai.mcpServer.nameLabel')"
        name="name"
        :rules="formRules.name"
      >
        <FormInput
          v-model:value="formData.name"
          allow-clear
          :maxlength="50"
          :placeholder="$t('pages.ai.mcpServer.namePlaceholder')"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.mcpServer.nameExtra') }}
      </div>
      <FormItem
        :label="$t('pages.ai.mcpServer.endpointLabel')"
        name="endpoint"
        :rules="formRules.endpoint"
      >
        <FormInput
          v-model:value="formData.endpoint"
          allow-clear
          :maxlength="500"
          placeholder="https://example.com/mcp"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.mcpServer.descriptionLabel')"
        name="description"
      >
        <FormTextArea
          v-model:value="formData.description"
          :rows="2"
          allow-clear
          :placeholder="$t('pages.ai.mcpServer.descriptionPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.mcpServer.statusLabel')"
        name="status"
        :rules="formRules.status"
      >
        <RadioGroup
          v-model:value="formData.status"
          button-style="solid"
          :options="statusOptions"
          option-type="button"
        />
      </FormItem>

      <Divider>{{ $t('pages.ai.mcpServer.headersSection') }}</Divider>
      <Alert
        v-if="isUpdate && formData.existingHeaderNames.length > 0"
        class="mb-4"
        :message="$t('pages.ai.mcpServer.existingHeadersTitle')"
        type="info"
      >
        <template #description>
          {{ $t('pages.ai.mcpServer.existingHeadersDescription') }}
        </template>
      </Alert>
      <FormItem
        :label="$t('pages.ai.mcpServer.headersLabel')"
        name="headerRows"
        :rules="formRules.headerRows"
        :extra="$t('pages.ai.mcpServer.headersExtra', { max: MAX_MCP_HEADERS })"
      >
        <div class="flex flex-col gap-2">
          <div
            v-if="
              isUpdate &&
              !formData.clearHeaders &&
              formData.existingHeaderNames.length > 0
            "
            class="flex flex-wrap items-center gap-1"
          >
            <span class="text-muted-foreground mr-1 text-xs">
              {{ $t('pages.ai.mcpServer.currentNames') }}
            </span>
            <Tag v-for="name in formData.existingHeaderNames" :key="name">
              {{ name }}
            </Tag>
          </div>
          <Checkbox
            v-if="isUpdate && formData.existingHeaderNames.length > 0"
            v-model:checked="formData.clearHeaders"
          >
            {{ $t('pages.ai.mcpServer.clearHeaders') }}
          </Checkbox>
          <Alert
            v-if="formData.clearHeaders"
            :message="$t('pages.ai.mcpServer.clearHeadersWarning')"
            type="warning"
          />
          <template v-else>
            <div
              v-for="(row, index) in formData.headerRows"
              :key="index"
              class="flex items-center gap-2"
            >
              <FormInput
                v-model:value="row.key"
                :disabled="headerEditorDisabled"
                :maxlength="1000"
                :placeholder="$t('pages.ai.mcpServer.headerNamePlaceholder')"
              />
              <FormInputPassword
                v-model:value="row.value"
                autocomplete="new-password"
                :disabled="headerEditorDisabled"
                :maxlength="1000"
                :placeholder="$t('pages.ai.mcpServer.headerValuePlaceholder')"
              />
              <a-button danger type="text" @click="removeHeaderRow(index)">
                {{ $t('pages.common.delete') }}
              </a-button>
            </div>
            <div>
              <a-button
                :disabled="
                  headerEditorDisabled ||
                  formData.headerRows.length >= MAX_MCP_HEADERS
                "
                @click="addHeaderRow"
              >
                {{ $t('pages.ai.mcpServer.addHeader') }}
              </a-button>
            </div>
            <div class="text-muted-foreground text-xs">
              {{
                isUpdate
                  ? $t('pages.ai.mcpServer.keepHeadersHint')
                  : $t('pages.ai.mcpServer.newHeadersHint')
              }}
            </div>
          </template>
        </div>
      </FormItem>

      <Alert
        v-if="probeResult"
        class="mt-4"
        closable
        show-icon
        :message="
          probeResult.connected
            ? $t('pages.ai.mcpServer.probeSuccess')
            : $t('pages.ai.mcpServer.probeFailed')
        "
        :type="probeResult.connected ? 'success' : 'error'"
        @close="probeResult = undefined"
      >
        <template #description>{{ probeResultText }}</template>
      </Alert>
      <div class="text-muted-foreground mt-2 text-xs leading-5">
        {{ $t('pages.ai.mcpServer.probeLimitHint') }}
      </div>
    </Form>

    <template #center-footer>
      <a-button
        v-access:code="['ai:mcp:probe']"
        :disabled="testDisabled"
        :loading="testing"
        @click="handleTest"
      >
        {{ $t('pages.ai.mcpServer.testConnection') }}
      </a-button>
    </template>
  </BasicDrawer>
</template>
