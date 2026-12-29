<script setup lang="ts">
import type { AiPrompt, AiPromptSlot } from '@/api/ai/prompt/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { ComponentPublicInstance } from 'vue';

import { computed, ref, shallowRef } from 'vue';
import { useRouter } from 'vue-router';

import { aiPromptAdd, aiPromptInfo, aiPromptUpdate } from '@/api/ai/prompt';
import { useVbenModal } from '@/components';
import { FormInput, FormTextArea as TextArea } from '@/components/global/form';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Form, FormItem, Tag } from 'antdv-next';

import { findSlot, loadPromptSlots, variableToken } from './prompt-slots';
import { findPromptTemplate } from './prompt-templates';

/** 回传保存后的标识：调用方（如智能体弹窗）可据此直接选中新资产 */
const emit = defineEmits<{ reload: [promptKey?: string] }>();

const router = useRouter();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

type FormData = {
  content: string;
  id?: ID;
  name: string;
  promptKey: string;
  remark: string;
  version?: number;
};

/** 近期改版常见的填写错误：保留原值而不静默吞掉，前端先给可见提示（硬校验在后端） */
const VARIABLE_PATTERN = /\{\{\s*([a-zA-Z0-9_]+)\s*\}\}/g;

function getDefaultValues(): FormData {
  return {
    content: '',
    id: undefined,
    name: '',
    promptKey: '',
    remark: '',
    version: undefined,
  };
}

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value
    ? t('pages.ai.prompt.editTitle')
    : t('pages.ai.prompt.addTitle'),
);
const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const contentRef = ref<ComponentPublicInstance>();

/** 编辑中的提示词详情：槽位判定与「改版会影响谁」都来自它 */
const current = shallowRef<AiPrompt>();
const slots = shallowRef<AiPromptSlot[]>([]);

/** 该提示词对应的平台槽位（新建立即识别：标识命中即按槽位约束提示） */
const slot = computed(() => findSlot(slots.value, formData.value.promptKey));

/** 正文里超出槽位白名单的变量（仅提示，后端保存时会拒绝） */
const unknownVariables = computed(() => {
  const allowed = slot.value?.variables ?? null;
  if (!allowed) {
    return [];
  }
  const found = [...formData.value.content.matchAll(VARIABLE_PATTERN)].map(
    (match) => match[1] ?? '',
  );
  return [...new Set(found)].filter((name) => !allowed.includes(name));
});

/** 锁定旧版本的草稿：保存后它们的发布会报版本冲突 */
const staleReferences = computed(() => {
  const version = current.value?.version ?? 1;
  return (current.value?.references ?? []).filter(
    (item) => item.scope === 'Draft' && item.pinnedVersion !== version,
  );
});

const staleNames = computed(() => {
  const names = staleReferences.value.slice(0, 3).map((item) => item.agentName);
  const rest = staleReferences.value.length - names.length;
  return rest > 0
    ? t('pages.ai.prompt.referenceNamesPart', {
        count: rest,
        names: names.join('、'),
      })
    : names.join('、');
});

const formRules: AntdFormRules<FormData> = {
  promptKey: [
    { required: true, message: t('pages.ai.prompt.promptKeyRequired') },
    { max: 100, message: t('pages.ai.prompt.promptKeyMaxLength') },
    {
      pattern: /^[a-z][a-z0-9._-]*$/,
      message: t('pages.ai.prompt.promptKeyPattern'),
    },
  ],
  name: [
    { required: true, message: t('pages.ai.prompt.nameRequired') },
    { max: 100, message: t('pages.ai.prompt.nameMaxLength') },
  ],
  content: [
    { required: true, message: t('pages.ai.prompt.contentRequired') },
    { max: 100_000, message: t('pages.ai.prompt.contentMaxLength') },
    {
      validator: async (_rule, value: string) => {
        if (!value?.trim()) {
          throw new Error(t('pages.ai.prompt.contentWhitespace'));
        }
      },
    },
  ],
  remark: [{ max: 500, message: t('pages.ai.prompt.remarkMaxLength') }],
};

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      slots.value = await loadPromptSlots();
      const { id, prefill, templateId } = modalApi.getData() as {
        id?: ID;
        /** 外部（如智能体模板）直接给定的预填内容，优先于内置模板 */
        prefill?: null | {
          content?: null | string;
          name?: null | string;
          promptKey?: null | string;
        };
        templateId?: string;
      };
      isUpdate.value = !!id;
      current.value = undefined;
      if (isUpdate.value && id) {
        const record = (await aiPromptInfo(id)) as AiPrompt;
        current.value = record;
        formData.value = {
          content: record.content,
          id: record.id,
          name: record.name,
          promptKey: record.promptKey,
          remark: record.remark ?? '',
          version: record.version ?? undefined,
        };
      } else if (prefill) {
        // 外部预填：正文/名称/标识均可选，缺省保持默认值，用户仍可自由修改
        formData.value = {
          ...getDefaultValues(),
          content: prefill.content ?? '',
          name: prefill.name ?? '',
          promptKey: prefill.promptKey ?? '',
        };
      } else {
        formData.value = getDefaultValues();
        // 从模板新建：只预填，用户仍可自由修改（模板不入库）
        const template = findPromptTemplate(templateId);
        if (template) {
          formData.value = {
            ...getDefaultValues(),
            content: t(template.contentKey),
            name: t(template.nameKey),
            promptKey: template.promptKey,
          };
        }
      }
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    // 改版会打断他人发布：先讲清影响面，再让用户决定
    if (
      isUpdate.value &&
      staleReferences.value.length > 0 &&
      !(await confirmImpact())
    ) {
      return;
    }

    const data = cloneDeep(formData.value);
    const payload = {
      ...data,
      name: data.name.trim(),
      promptKey: data.promptKey.trim(),
      remark: data.remark.trim() || null,
    };
    await (isUpdate.value ? aiPromptUpdate(payload) : aiPromptAdd(payload));
    resetInitialized();
    emit('reload', payload.promptKey);
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

/** 保存前的改版影响确认：给出「去处理」与「仍然保存」两个出口。 */
function confirmImpact(): Promise<boolean> {
  return new Promise<boolean>((resolve) => {
    window.modal.confirm({
      title: t('pages.ai.prompt.saveWithImpactTitle'),
      content: t('pages.ai.prompt.saveWithImpactContent', {
        count: staleReferences.value.length,
        names: staleNames.value,
        version: (formData.value.version ?? 1) + 1,
      }),
      okText: t('pages.ai.prompt.saveAnyway'),
      cancelText: t('pages.ai.prompt.goFixReference'),
      okType: 'danger',
      onOk: () => resolve(true),
      onCancel: () => {
        resolve(false);
        goFixReference();
      },
    });
  });
}

/** 深链到智能体页处理引用（智能体页已支持 ?agentId= 直达草稿） */
function goFixReference() {
  const target = staleReferences.value[0];
  if (!target) {
    return;
  }
  modalApi.close();
  resetInitialized();
  void router.push({
    path: '/ai/agent',
    query: { agentId: String(target.agentId), agentName: target.agentName },
  });
}

/** 变量插入光标处：拿原生 textarea 的 selection 位置，避免只能追加到末尾。 */
function insertVariable(name: string) {
  const placeholder = `{{${name}}}`;
  const root = contentRef.value?.$el as Element | undefined;
  // ref 可能尚未落到真实 DOM（懒渲染/单测桩），此时退化为追加，不能抛
  const textarea =
    root && typeof root.querySelector === 'function'
      ? root.tagName === 'TEXTAREA'
        ? (root as HTMLTextAreaElement)
        : root.querySelector('textarea')
      : null;
  if (!textarea) {
    formData.value.content = `${formData.value.content}${placeholder}`;
    return;
  }

  const start = textarea.selectionStart ?? formData.value.content.length;
  const end = textarea.selectionEnd ?? start;
  const content = formData.value.content;
  formData.value.content = `${content.slice(0, start)}${placeholder}${content.slice(end)}`;
  requestAnimationFrame(() => {
    textarea.focus();
    textarea.setSelectionRange(
      start + placeholder.length,
      start + placeholder.length,
    );
  });
}

async function restoreBuiltIn() {
  const builtIn = slot.value?.builtInContent;
  if (!builtIn) {
    return;
  }
  const confirmed = await new Promise<boolean>((resolve) => {
    window.modal.confirm({
      title: t('pages.ai.prompt.restoreBuiltIn'),
      content: t('pages.ai.prompt.restoreBuiltInConfirm'),
      okText: t('pages.common.confirm'),
      cancelText: t('pages.common.cancel'),
      onOk: () => resolve(true),
      onCancel: () => resolve(false),
    });
  });
  if (confirmed) {
    formData.value.content = builtIn;
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  current.value = undefined;
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="760">
    <Alert
      v-if="slot"
      class="!mb-4"
      :message="$t('pages.ai.prompt.slotNotice')"
      show-icon
      type="warning"
    >
      <template #description>
        <div class="flex flex-col gap-1">
          <span>
            <span class="font-medium">{{ slot.displayName }}</span>
            <span class="font-mono text-xs opacity-80">（{{ slot.key }}）</span>
          </span>
          <span class="text-xs opacity-80">{{ slot.description }}</span>
        </div>
      </template>
    </Alert>

    <div
      v-if="staleReferences.length > 0"
      class="mb-3 text-xs text-amber-600"
      role="status"
    >
      {{
        $t('pages.ai.prompt.referenceStaleTip', {
          count: staleReferences.length,
        })
      }}
    </div>

    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        :label="$t('pages.ai.prompt.promptKey')"
        name="promptKey"
        :rules="formRules.promptKey"
        :tooltip="$t('pages.ai.prompt.promptKeyExtra')"
      >
        <FormInput
          v-model:value="formData.promptKey"
          allow-clear
          :disabled="isUpdate"
          :maxlength="100"
          class="w-full font-mono"
          :placeholder="$t('pages.ai.prompt.promptKeyPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.name')"
        name="name"
        :rules="formRules.name"
      >
        <FormInput
          v-model:value="formData.name"
          allow-clear
          :maxlength="100"
          class="w-full"
          :placeholder="$t('pages.ai.prompt.namePlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.content')"
        name="content"
        :rules="formRules.content"
      >
        <div class="flex w-full flex-col gap-2">
          <div
            v-if="slot"
            class="flex flex-wrap items-center justify-between gap-2"
          >
            <div class="flex flex-wrap items-center gap-1.5">
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.ai.prompt.slotVariables') }}
              </span>
              <Tag
                v-for="name in slot.variables"
                :key="name"
                class="cursor-pointer font-mono"
                color="blue"
                @click="insertVariable(name)"
              >
                {{ variableToken(name) }}
              </Tag>
              <span
                v-if="slot.variables.length === 0"
                class="text-muted-foreground text-xs"
              >
                {{ $t('pages.ai.prompt.slotVariablesEmpty') }}
              </span>
            </div>
            <Button size="small" type="link" @click="restoreBuiltIn">
              {{ $t('pages.ai.prompt.restoreBuiltIn') }}
            </Button>
          </div>
          <TextArea
            ref="contentRef"
            v-model:value="formData.content"
            :maxlength="100_000"
            :rows="12"
            allow-clear
            class="w-full"
            :placeholder="$t('pages.ai.prompt.contentPlaceholder')"
          />
          <div
            v-if="unknownVariables.length > 0"
            class="text-xs text-red-600"
            role="alert"
          >
            {{
              $t('pages.ai.prompt.slotUnknownVariable', {
                names: unknownVariables.join('、'),
              })
            }}
          </div>
        </div>
      </FormItem>
      <FormItem
        :label="$t('pages.ai.prompt.remark')"
        name="remark"
        :rules="formRules.remark"
      >
        <TextArea
          v-model:value="formData.remark"
          :maxlength="500"
          :rows="3"
          allow-clear
          class="w-full"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
