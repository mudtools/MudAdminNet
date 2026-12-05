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
import {
  Alert,
  Checkbox,
  Divider,
  Form,
  FormItem,
  RadioGroup,
  Select,
  Tag,
} from 'antdv-next';

import {
  buildAiMcpProbePayload,
  buildAiMcpServerPayload,
  createAiMcpServerFormValues,
  MAX_MCP_HEADERS,
  MCP_STATUS_OPTIONS,
  MCP_TRANSPORT_OPTIONS,
  normalizeAiMcpHeaderRows,
  toAiMcpServerFormValues,
  validateAiMcpEndpoint,
} from './model';
import { formatMcpProbeResult } from './test-result';

const emit = defineEmits<{ reload: [] }>();

type FormData = AiMcpServerFormValues;

const isUpdate = ref(false);
const testing = ref(false);
const probeResult = ref<AiMcpServerProbeResult>();
const formData = ref<FormData>(createAiMcpServerFormValues());
const formInstance = ref<FormInstance>();

const title = computed(() =>
  isUpdate.value ? '编辑 MCP 服务' : '新增 MCP 服务',
);
const isStdio = computed(() => formData.value.transportType === 'stdio');
const headerEditorDisabled = computed(() => formData.value.clearHeaders);
const environmentEditorDisabled = computed(
  () => formData.value.clearEnvironment,
);
const testDisabled = computed(
  () =>
    testing.value ||
    (isStdio.value
      ? !formData.value.command.trim()
      : !formData.value.endpoint.trim()),
);
const probeResultText = computed(() =>
  probeResult.value ? formatMcpProbeResult(probeResult.value) : '',
);

const formRules = ref<AntdFormRules<FormData>>({
  name: [
    { required: true, message: '请输入 MCP 服务名称' },
    { max: 50, message: 'MCP 服务名称不能超过 50 个字符' },
    {
      validator: async (_rule, value: string) => {
        if (!value || /^[a-z0-9][a-z0-9_-]*$/.test(value)) {
          return;
        }
        throw new Error(
          '名称必须以小写字母或数字开头，仅允许小写字母、数字、连字符与下划线',
        );
      },
    },
  ],
  endpoint: [
    {
      validator: async (_rule, value: string) => {
        if (formData.value.transportType === 'stdio') {
          return;
        }
        if (!value || !value.trim()) {
          throw new Error('请输入 MCP 服务端点');
        }
        const error = validateAiMcpEndpoint(value ?? '');
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  status: [{ required: true, message: '请选择服务状态' }],
  headerRows: [
    {
      validator: async (_rule, value: AiMcpHeaderRow[]) => {
        const rows = value ?? [];
        if (
          formData.value.clearHeaders &&
          rows.some((row) => row.key.trim() || row.value)
        ) {
          throw new Error('清空请求头与填写新请求头不能同时进行');
        }
        normalizeAiMcpHeaderRows(rows);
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
      transportType: formData.value.transportType,
      command: formData.value.command,
      arguments: formData.value.arguments,
      headerRows: formData.value.headerRows,
      clearHeaders: formData.value.clearHeaders,
      environmentRows: formData.value.environmentRows,
      clearEnvironment: formData.value.clearEnvironment,
    }),
  () => {
    if (formData.value.clearHeaders) {
      formData.value.headerRows = [];
    }
    if (formData.value.clearEnvironment) {
      formData.value.environmentRows = [];
    }
    probeResult.value = undefined;
  },
);

function addHeaderRow() {
  if (formData.value.headerRows.length >= MAX_MCP_HEADERS) {
    window.message.warning(`MCP 请求头最多填写 ${MAX_MCP_HEADERS} 项`);
    return;
  }
  formData.value.headerRows.push({ key: '', value: '' });
}

function removeHeaderRow(index: number) {
  formData.value.headerRows.splice(index, 1);
}

function addEnvironmentRow() {
  if (formData.value.environmentRows.length >= MAX_MCP_HEADERS) {
    window.message.warning(`环境变量最多填写 ${MAX_MCP_HEADERS} 项`);
    return;
  }
  formData.value.environmentRows.push({ key: '', value: '' });
}

function removeEnvironmentRow(index: number) {
  formData.value.environmentRows.splice(index, 1);
}

async function handleTest() {
  testing.value = true;
  try {
    if (!isStdio.value) {
      const endpointError = validateAiMcpEndpoint(formData.value.endpoint);
      if (endpointError) {
        window.message.error(endpointError);
        return;
      }
    }
    const result = await aiMcpServerProbe(
      buildAiMcpProbePayload(formData.value),
    );
    probeResult.value = result;
  } catch (error) {
    window.message.error(
      error instanceof Error ? error.message : 'MCP 连接测试失败',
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
          throw new Error('MCP 服务不存在或已被删除，请刷新列表');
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
      <Divider>基本信息</Divider>
      <FormItem label="服务名称" name="name" :rules="formRules.name">
        <FormInput
          v-model:value="formData.name"
          allow-clear
          :maxlength="50"
          placeholder="如 knowledge-docs"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        名称用于唯一标识服务；小写字母或数字开头，可包含小写字母、数字、连字符和下划线。
      </div>
      <FormItem label="传输类型" name="transportType">
        <Select
          v-model:value="formData.transportType"
          :options="MCP_TRANSPORT_OPTIONS"
        />
      </FormItem>
      <template v-if="isStdio">
        <FormItem label="启动命令" name="command" required>
          <FormInput
            v-model:value="formData.command"
            allow-clear
            :maxlength="500"
            placeholder="如 npx"
          />
        </FormItem>
        <FormItem
          label="启动参数"
          name="arguments"
          extra="最多 50 项；仅 stdio 传输生效"
        >
          <Select
            v-model:value="formData.arguments"
            mode="tags"
            :options="[]"
            placeholder="输入后回车添加，如 -y @modelcontextprotocol/server-filesystem"
          />
        </FormItem>
      </template>
      <FormItem
        v-else
        label="服务端点"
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
      <FormItem label="说明" name="description">
        <FormTextArea
          v-model:value="formData.description"
          :rows="2"
          allow-clear
          placeholder="说明该服务的用途"
        />
      </FormItem>
      <FormItem label="状态" name="status" :rules="formRules.status">
        <RadioGroup
          v-model:value="formData.status"
          button-style="solid"
          :options="MCP_STATUS_OPTIONS"
          option-type="button"
        />
      </FormItem>

      <Divider>请求头</Divider>
      <Alert
        v-if="isUpdate && formData.existingHeaderNames.length > 0"
        class="mb-4"
        message="已有请求头仅展示名称，明文无法回显"
        type="info"
      >
        <template #description>
          未填写新请求头并保存时保持原值；填写后会整体替换，请填写需要保留的完整请求头集合。
        </template>
      </Alert>
      <FormItem
        label="请求头"
        name="headerRows"
        :rules="formRules.headerRows"
        extra="最多 30 项；名称和值均不能超过 1000 个字符。"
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
            <span class="text-muted-foreground mr-1 text-xs">当前名称：</span>
            <Tag v-for="name in formData.existingHeaderNames" :key="name">
              {{ name }}
            </Tag>
          </div>
          <Checkbox
            v-if="isUpdate && formData.existingHeaderNames.length > 0"
            v-model:checked="formData.clearHeaders"
          >
            清空已有请求头（保存后生效）
          </Checkbox>
          <Alert
            v-if="formData.clearHeaders"
            message="保存后将清空已有请求头"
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
                placeholder="请求头名称"
              />
              <FormInputPassword
                v-model:value="row.value"
                autocomplete="new-password"
                :disabled="headerEditorDisabled"
                :maxlength="1000"
                placeholder="请求头值"
              />
              <a-button danger type="text" @click="removeHeaderRow(index)">
                删除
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
                新增请求头
              </a-button>
            </div>
            <div class="text-muted-foreground text-xs">
              {{
                isUpdate
                  ? '保持已有请求头时无需填写；填写新请求头会整体替换，请重新填入需要保留的全部键值。'
                  : '可填写调用服务所需的请求头；留空表示不添加。'
              }}
            </div>
          </template>
        </div>
      </FormItem>

      <template v-if="isStdio">
        <Divider>环境变量</Divider>
        <Alert
          v-if="isUpdate && formData.existingEnvironmentNames.length > 0"
          class="mb-4"
          message="已有环境变量仅展示名称，明文无法回显"
          type="info"
        >
          <template #description>
            未填写新环境变量并保存时保持原值；填写后会整体替换。
          </template>
        </Alert>
        <div class="flex flex-col gap-2">
          <div
            v-if="
              isUpdate &&
              !formData.clearEnvironment &&
              formData.existingEnvironmentNames.length > 0
            "
            class="flex flex-wrap items-center gap-1"
          >
            <span class="text-muted-foreground mr-1 text-xs">当前名称：</span>
            <Tag v-for="name in formData.existingEnvironmentNames" :key="name">
              {{ name }}
            </Tag>
          </div>
          <Checkbox
            v-if="isUpdate && formData.existingEnvironmentNames.length > 0"
            v-model:checked="formData.clearEnvironment"
          >
            清空已有环境变量（保存后生效）
          </Checkbox>
          <template v-else>
            <div
              v-for="(row, index) in formData.environmentRows"
              :key="index"
              class="flex items-center gap-2"
            >
              <FormInput
                v-model:value="row.key"
                :disabled="environmentEditorDisabled"
                :maxlength="200"
                placeholder="变量名，如 API_KEY"
              />
              <FormInputPassword
                v-model:value="row.value"
                autocomplete="new-password"
                :disabled="environmentEditorDisabled"
                :maxlength="1000"
                placeholder="变量值"
              />
              <a-button danger type="text" @click="removeEnvironmentRow(index)">
                删除
              </a-button>
            </div>
            <div>
              <a-button
                :disabled="
                  environmentEditorDisabled ||
                  formData.environmentRows.length >= MAX_MCP_HEADERS
                "
                @click="addEnvironmentRow"
              >
                新增环境变量
              </a-button>
            </div>
          </template>
        </div>
      </template>

      <Alert
        v-if="probeResult"
        class="mt-4"
        closable
        show-icon
        :message="probeResult.connected ? '连接测试成功' : '连接测试失败'"
        :type="probeResult.connected ? 'success' : 'error'"
        @close="probeResult = undefined"
      >
        <template #description>{{ probeResultText }}</template>
      </Alert>
      <div class="text-muted-foreground mt-2 text-xs leading-5">
        连接测试只使用当前填写的请求头，不会读取已保存的明文；需要鉴权的服务请先重新填写完整请求头再测试。
      </div>
    </Form>

    <template #center-footer>
      <a-button
        v-access:code="['ai:mcp:probe']"
        :disabled="testDisabled"
        :loading="testing"
        @click="handleTest"
      >
        测试连接
      </a-button>
    </template>
  </BasicDrawer>
</template>
