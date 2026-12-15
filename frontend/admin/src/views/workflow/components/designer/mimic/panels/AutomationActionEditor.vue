<script setup lang="ts">
import type { FlowConnectorOption } from '@/api/workflow/connector/model';
import type { AutomationAction } from '@mud/workflow/core';

import { computed, onMounted, ref } from 'vue';

import { flowConnectorOptions } from '@/api/workflow/connector';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Button, Input, Select, TextArea } from 'antdv-next';

const props = defineProps<{
  action: AutomationAction;
  disabled: boolean;
  index: number;
  total: number;
}>();

const emit = defineEmits<{
  move: [offset: number];
  patch: [patch: Record<string, any>];
  remove: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

type HttpAction = Extract<AutomationAction, { type: 'http' }>;
type VariableAction = Extract<AutomationAction, { type: 'variable' }>;
type MessageAction = Extract<AutomationAction, { type: 'message' }>;

const connectors = ref<FlowConnectorOption[]>([]);

// 设计器可能没有连接器查看权限：拉取失败时退化为直连地址输入，不影响节点编辑
onMounted(async () => {
  try {
    connectors.value = await flowConnectorOptions();
  } catch {
    connectors.value = [];
  }
});

const connectorSelectOptions = computed(() => [
  { label: t('pages.workflow.mimic.automationAction.directUrl'), value: '' },
  ...connectors.value.map((item) => ({
    label: `${item.name} (${item.method} ${item.code})`,
    value: item.code,
  })),
]);

const asHttp = (action: AutomationAction) => action as HttpAction;
const asVariable = (action: AutomationAction) => action as VariableAction;
const asMessage = (action: AutomationAction) => action as MessageAction;

/** 接收人：设计器里存的是逗号串，选择器界面用数组，提交时再拼回串以保持后端契约 */
const userSource = createUserSelectorSource();
const receiverIds = computed(() =>
  String(asMessage(props.action).userIds ?? '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean),
);
function setReceiverIds(value: string | string[] | undefined) {
  const list = Array.isArray(value) ? value : value ? [value] : [];
  emit('patch', { userIds: list.join(',') });
}

const headerEntries = (action: AutomationAction): [string, string][] =>
  Object.entries(asHttp(action).headers ?? {});

function changeType(value: string) {
  if (value === 'http') {
    emit('patch', {
      body: '',
      connectorCode: undefined,
      method: 'POST',
      type: value,
      url: '',
    });
  } else if (value === 'variable') {
    emit('patch', { key: '', type: value, value: '' });
  } else {
    emit('patch', { content: '', type: value, userIds: '' });
  }
}

function setHeader(headerIndex: number, key: string, value: string) {
  if (props.action.type !== 'http') return;
  const entries = Object.entries(props.action.headers ?? {});
  entries[headerIndex] = [key, value];
  emit('patch', {
    headers: Object.fromEntries(entries.filter(([k]) => k.trim())),
  });
}

function addHeader() {
  if (props.action.type !== 'http') return;
  emit('patch', {
    headers: { ...(props.action.headers ?? {}), '': '' },
  });
}

function removeHeader(headerIndex: number) {
  if (props.action.type !== 'http') return;
  const entries = Object.entries(props.action.headers ?? {}).filter(
    (_item, i) => i !== headerIndex,
  );
  emit('patch', { headers: Object.fromEntries(entries) });
}
</script>

<template>
  <div class="border-border flex flex-col gap-2 rounded-md border p-2">
    <div class="flex items-center gap-2">
      <Select
        :value="action.type"
        size="small"
        class="w-28"
        :disabled="disabled"
        :options="[
          {
            label: $t('pages.workflow.mimic.automationAction.typeHttp'),
            value: 'http',
          },
          {
            label: $t('pages.workflow.mimic.automationAction.typeVariable'),
            value: 'variable',
          },
          {
            label: $t('pages.workflow.mimic.automationAction.typeMessage'),
            value: 'message',
          },
        ]"
        @update:value="(value: any) => changeType(value)"
      />
      <div class="flex-1" />
      <Button
        size="small"
        type="text"
        :disabled="disabled || index === 0"
        @click="emit('move', -1)"
      >
        {{ $t('pages.workflow.mimic.automationAction.up') }}
      </Button>
      <Button
        size="small"
        type="text"
        :disabled="disabled || index === total - 1"
        @click="emit('move', 1)"
      >
        {{ $t('pages.workflow.mimic.automationAction.down') }}
      </Button>
      <Button
        size="small"
        type="text"
        danger
        :disabled="disabled"
        @click="emit('remove')"
      >
        {{ $t('pages.workflow.mimic.automationAction.delete') }}
      </Button>
    </div>

    <template v-if="action.type === 'http'">
      <div class="flex gap-2">
        <Select
          :value="asHttp(action).connectorCode ?? ''"
          size="small"
          class="w-52"
          :disabled="disabled"
          :options="connectorSelectOptions"
          @update:value="
            (value: any) => emit('patch', { connectorCode: value || undefined })
          "
        />
        <Select
          v-if="!asHttp(action).connectorCode"
          :value="action.method"
          size="small"
          class="w-24"
          :disabled="disabled"
          :options="
            ['GET', 'POST', 'PUT', 'DELETE'].map((value) => ({
              label: value,
              value,
            }))
          "
          @update:value="(value: any) => emit('patch', { method: value })"
        />
        <Input
          :value="asHttp(action).url ?? ''"
          size="small"
          :placeholder="
            asHttp(action).connectorCode
              ? $t('pages.workflow.mimic.automationAction.relativeUrl')
              : 'https://example.com/hook'
          "
          :disabled="disabled"
          @update:value="(value: string) => emit('patch', { url: value })"
        />
      </div>
      <div class="flex flex-col gap-1">
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.automationAction.headers')
          }}</span>
          <Button v-if="!disabled" size="small" type="link" @click="addHeader">
            {{ $t('pages.workflow.mimic.automationAction.addHeader') }}
          </Button>
        </div>
        <div
          v-for="(header, headerIndex) in headerEntries(action)"
          :key="headerIndex"
          class="flex gap-2"
        >
          <Input
            :value="header[0]"
            size="small"
            placeholder="Header"
            :disabled="disabled"
            @update:value="
              (next: string) => setHeader(headerIndex, next, header[1])
            "
          />
          <Input
            :value="header[1]"
            size="small"
            :placeholder="
              $t('pages.workflow.mimic.automationAction.headerValue')
            "
            :disabled="disabled"
            @update:value="
              (next: string) => setHeader(headerIndex, header[0], next)
            "
          />
          <Button
            v-if="!disabled"
            size="small"
            type="text"
            danger
            @click="removeHeader(headerIndex)"
          >
            {{ $t('pages.workflow.mimic.automationAction.delete') }}
          </Button>
        </div>
      </div>
      <TextArea
        :value="asHttp(action).body"
        :rows="2"
        :placeholder="
          $t('pages.workflow.mimic.automationAction.bodyPlaceholder')
        "
        :disabled="disabled"
        @update:value="
          (value?: string | number) =>
            emit('patch', { body: String(value ?? '') })
        "
      />
    </template>

    <template v-else-if="action.type === 'variable'">
      <div class="flex gap-2">
        <Input
          :value="asVariable(action).key"
          size="small"
          :placeholder="
            $t('pages.workflow.mimic.automationAction.variableNamePlaceholder')
          "
          :disabled="disabled"
          @update:value="(value: string) => emit('patch', { key: value })"
        />
        <Input
          :value="asVariable(action).value"
          size="small"
          :placeholder="
            $t('pages.workflow.mimic.automationAction.variableValuePlaceholder')
          "
          :disabled="disabled"
          @update:value="(value: string) => emit('patch', { value })"
        />
      </div>
    </template>

    <template v-else>
      <SelectorField
        :columns="userSelectorColumns(t)"
        :disabled="disabled"
        :labels="userSelectorLabels(t)"
        :model-value="receiverIds"
        mode="multiple"
        :placeholder="
          $t('pages.workflow.mimic.automationAction.userIdsPlaceholder')
        "
        :source="userSource"
        :status-options="userStatusOptions(t)"
        :title="$t('pages.workflow.mimic.automationAction.userIdsPlaceholder')"
        @update:model-value="setReceiverIds"
      />
      <TextArea
        :value="asMessage(action).content"
        :rows="2"
        :placeholder="
          $t('pages.workflow.mimic.automationAction.messageContentPlaceholder')
        "
        :disabled="disabled"
        @update:value="
          (value?: string | number) =>
            emit('patch', { content: String(value ?? '') })
        "
      />
    </template>
  </div>
</template>
