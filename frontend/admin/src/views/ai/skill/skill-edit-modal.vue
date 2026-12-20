<script setup lang="ts">
import type {
  AiSkill,
  AiSkillMetadata,
  AiSkillVersionDetail,
} from '@/api/ai/skill/model';
import type { ID } from '@/api/common';

import type { SkillMetadataField, SkillMetadataForm } from './helpers';

import { computed, ref, watch } from 'vue';

import { aiSkillCreateVersion, aiSkillVersionDetail } from '@/api/ai/skill';
import { useI18n } from '@mud/ui/locales';
import { Alert, Input, InputNumber, Modal, Spin, Tag } from 'antdv-next';

import {
  fromMetadataForm,
  SKILL_METADATA_LIMITS,
  splitMetadataList,
  toMetadataForm,
  validateMetadataForm,
} from './helpers';

const props = defineProps<{
  open: boolean;
  skill: AiSkill | null;
}>();

const emit = defineEmits<{
  saved: [detail: AiSkillVersionDetail];
  'update:open': [value: boolean];
}>();

const { TextArea } = Input;

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const MAX_DESCRIPTION = 1000;
const MAX_CONTENT = 20_000;
const MAX_REMARK = 500;

const visible = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});

const loading = ref(false);
const saving = ref(false);
const loadFailed = ref(false);
const errorText = ref('');
const baseVersionId = ref<ID>('');
const baseVersionNo = ref(0);
const loaded = ref<AiSkillVersionDetail | null>(null);
const description = ref('');
const content = ref('');
const remark = ref('');
const metaForm = ref<SkillMetadataForm>(toMetadataForm());

const nextVersionNo = computed(() => baseVersionNo.value + 1);
const descriptionCount = computed(() => description.value.length);
const contentCount = computed(() => content.value.length);
const remarkCount = computed(() => remark.value.length);

const META_FIELD_LABEL_KEYS: Record<SkillMetadataField, string> = {
  boundTools: 'pages.ai.skill.metaBoundTools',
  intents: 'pages.ai.skill.metaIntents',
  mcpServerIds: 'pages.ai.skill.metaMcpServerIds',
  requiredPermissions: 'pages.ai.skill.metaRequiredPermissions',
  tags: 'pages.ai.skill.metaTags',
  variables: 'pages.ai.skill.metaVariables',
};

const META_FIELD_PLACEHOLDER_KEYS: Record<SkillMetadataField, string> = {
  boundTools: 'pages.ai.skill.editMetaBoundToolsPlaceholder',
  intents: 'pages.ai.skill.editMetaIntentsPlaceholder',
  mcpServerIds: 'pages.ai.skill.editMetaMcpServerIdsPlaceholder',
  requiredPermissions: 'pages.ai.skill.editMetaRequiredPermissionsPlaceholder',
  tags: 'pages.ai.skill.editMetaTagsPlaceholder',
  variables: 'pages.ai.skill.editMetaVariablesPlaceholder',
};

function metaFieldLabel(field: SkillMetadataField): string {
  return t(META_FIELD_LABEL_KEYS[field]);
}

function normalizeMetadata(metadata?: AiSkillMetadata | null): AiSkillMetadata {
  return fromMetadataForm(toMetadataForm(metadata));
}

const META_ISSUE_MESSAGE_KEYS = {
  itemTooLong: 'ItemTooLong',
  listTooMany: 'ListTooMany',
  variableInvalid: 'VariableInvalid',
  versionTooLong: 'VersionTooLong',
} as const;

function metadataIssueText(): string {
  const issue = validateMetadataForm(metaForm.value)[0];
  if (!issue) {
    return '';
  }
  const messageKey = `pages.ai.skill.editMeta${
    META_ISSUE_MESSAGE_KEYS[issue.key]
  }`;
  if (issue.key === 'variableInvalid') {
    return t(messageKey, { name: issue.name });
  }
  if (issue.key === 'versionTooLong') {
    return t(messageKey, { max: issue.max });
  }
  return t(messageKey, {
    field: metaFieldLabel(issue.field as SkillMetadataField),
    max: issue.max,
  });
}

function normalizeContent(value: string) {
  return value.replaceAll('\r\n', '\n').replaceAll('\r', '\n').trim();
}

async function loadLatest(skill: AiSkill) {
  loading.value = true;
  loadFailed.value = false;
  errorText.value = '';
  try {
    const detail = await aiSkillVersionDetail(skill.latestVersionId);
    loaded.value = detail;
    baseVersionId.value = detail.id;
    baseVersionNo.value = detail.versionNo;
    description.value = detail.description;
    content.value = detail.content;
    remark.value = '';
    metaForm.value = toMetadataForm(detail.metadata);
  } catch (error) {
    loadFailed.value = true;
    errorText.value =
      error instanceof Error
        ? error.message
        : t('pages.ai.skill.editLoadFailed');
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.open, props.skill] as const,
  ([open, skill]) => {
    if (open && skill) {
      void loadLatest(skill);
    }
  },
  { immediate: true },
);

function validate(): string {
  const descriptionValue = description.value.trim();
  if (!descriptionValue) {
    return t('pages.ai.skill.editDescriptionRequired');
  }
  if (descriptionValue.includes('\n') || descriptionValue.includes('\r')) {
    return t('pages.ai.skill.editDescriptionSingleLine');
  }
  if (descriptionValue.length > MAX_DESCRIPTION) {
    return t('pages.ai.skill.editDescriptionTooLong', {
      max: MAX_DESCRIPTION,
    });
  }
  const contentValue = normalizeContent(content.value);
  if (!contentValue) {
    return t('pages.ai.skill.editContentRequired');
  }
  if (contentValue.length > MAX_CONTENT) {
    return t('pages.ai.skill.editContentTooLong', { max: MAX_CONTENT });
  }
  if (remark.value.trim().length > MAX_REMARK) {
    return t('pages.ai.skill.editRemarkTooLong', { max: MAX_REMARK });
  }
  const metaIssue = metadataIssueText();
  if (metaIssue) {
    return metaIssue;
  }
  const submittedMetadata = fromMetadataForm(metaForm.value);
  const base = loaded.value;
  if (
    base &&
    descriptionValue === base.description &&
    contentValue === base.content &&
    JSON.stringify(submittedMetadata) ===
      JSON.stringify(normalizeMetadata(base.metadata))
  ) {
    return t('pages.ai.skill.editUnchanged');
  }
  return '';
}

async function submit() {
  const skill = props.skill;
  if (!skill || !baseVersionId.value || saving.value || loading.value) {
    return;
  }
  const validation = validate();
  if (validation) {
    errorText.value = validation;
    window.message.warning(validation);
    return;
  }
  errorText.value = '';
  saving.value = true;
  try {
    const detail = await aiSkillCreateVersion(skill.id, {
      baseVersionId: baseVersionId.value,
      content: content.value,
      description: description.value.trim(),
      metadata: fromMetadataForm(metaForm.value),
      remark: remark.value.trim() || undefined,
    });
    window.message.success(
      t('pages.ai.skill.editSuccess', { version: detail.versionNo }),
    );
    emit('saved', detail);
    visible.value = false;
  } catch (error) {
    errorText.value =
      error instanceof Error ? error.message : t('pages.ai.skill.editFailed');
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <Modal
    v-model:open="visible"
    :confirm-loading="saving"
    :title="$t('pages.ai.skill.editTitle')"
    :width="760"
    @ok="submit"
  >
    <Spin :spinning="loading">
      <div class="flex flex-col gap-4 pt-2 text-sm">
        <Alert
          :message="
            $t('pages.ai.skill.editVersionTip', { version: nextVersionNo })
          "
          show-icon
          type="info"
        />
        <Alert
          v-if="loadFailed && errorText"
          :message="errorText"
          show-icon
          type="error"
        />
        <Alert
          v-else-if="errorText"
          :message="errorText"
          show-icon
          type="warning"
        />

        <div v-if="skill" class="flex items-center gap-2">
          <span class="text-muted-foreground w-20 shrink-0">
            {{ $t('pages.ai.skill.columnName') }}
          </span>
          <Tag class="font-mono">{{ skill.name }}</Tag>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.editNameReadonlyHint') }}
          </span>
        </div>

        <div class="flex flex-col gap-1">
          <div class="flex items-center justify-between">
            <label class="font-medium" for="skill-edit-description">
              {{ $t('pages.ai.skill.editDescriptionLabel') }}
            </label>
            <span
              class="text-muted-foreground text-xs"
              :class="{ 'text-red-500': descriptionCount > MAX_DESCRIPTION }"
            >
              {{ descriptionCount }} / {{ MAX_DESCRIPTION }}
            </span>
          </div>
          <TextArea
            id="skill-edit-description"
            v-model:value="description"
            class="edit-description"
            :disabled="loading || loadFailed"
            :maxlength="MAX_DESCRIPTION"
            :placeholder="$t('pages.ai.skill.editDescriptionPlaceholder')"
            :rows="2"
          />
        </div>

        <div class="flex flex-col gap-1">
          <div class="flex items-center justify-between">
            <label class="font-medium" for="skill-edit-content">
              {{ $t('pages.ai.skill.editContentLabel') }}
            </label>
            <span
              class="text-muted-foreground text-xs"
              :class="{ 'text-red-500': contentCount > MAX_CONTENT }"
            >
              {{ contentCount }} / {{ MAX_CONTENT }}
            </span>
          </div>
          <TextArea
            id="skill-edit-content"
            v-model:value="content"
            class="edit-content font-mono"
            :disabled="loading || loadFailed"
            :maxlength="MAX_CONTENT"
            :placeholder="$t('pages.ai.skill.editContentPlaceholder')"
            :rows="16"
          />
        </div>

        <div class="flex flex-col gap-3 rounded border p-3">
          <div class="flex items-start justify-between gap-3">
            <span class="font-medium">
              {{ $t('pages.ai.skill.editMetaTitle') }}
            </span>
            <span class="text-muted-foreground text-right text-xs">
              {{ $t('pages.ai.skill.editMetaHint') }}
            </span>
          </div>

          <div class="grid grid-cols-2 gap-3">
            <div class="flex flex-col gap-1">
              <label class="text-xs" for="skill-edit-meta-version">
                {{ $t('pages.ai.skill.editMetaVersionLabel') }}
              </label>
              <Input
                id="skill-edit-meta-version"
                v-model:value="metaForm.version"
                :disabled="loading || loadFailed"
                :maxlength="SKILL_METADATA_LIMITS.versionChars"
                :placeholder="$t('pages.ai.skill.editMetaVersionPlaceholder')"
              />
            </div>
            <div class="flex flex-col gap-1">
              <label class="text-xs" for="skill-edit-meta-priority">
                {{ $t('pages.ai.skill.editMetaPriorityLabel') }}
              </label>
              <InputNumber
                id="skill-edit-meta-priority"
                v-model:value="metaForm.priority"
                class="w-full"
                :disabled="loading || loadFailed"
                :max="999999"
                :min="0"
              />
            </div>
          </div>

          <div
            v-for="field in [
              'tags',
              'intents',
              'boundTools',
              'requiredPermissions',
              'mcpServerIds',
              'variables',
            ] as SkillMetadataField[]"
            :key="field"
            class="flex flex-col gap-1"
          >
            <div class="flex items-center justify-between">
              <label class="text-xs" :for="`skill-edit-meta-${field}`">
                {{ metaFieldLabel(field) }}
              </label>
              <span class="text-muted-foreground text-xs">
                {{ splitMetadataList(metaForm[field]).length }} /
                {{ SKILL_METADATA_LIMITS[field] }}
              </span>
            </div>
            <Input
              :id="`skill-edit-meta-${field}`"
              v-model:value="metaForm[field]"
              :disabled="loading || loadFailed"
              :placeholder="$t(META_FIELD_PLACEHOLDER_KEYS[field])"
            />
            <span
              v-if="field === 'mcpServerIds'"
              class="text-muted-foreground text-xs"
            >
              {{ $t('pages.ai.skill.editMetaMcpHint') }}
            </span>
          </div>
        </div>

        <div class="flex flex-col gap-1">
          <div class="flex items-center justify-between">
            <label class="font-medium" for="skill-edit-remark">
              {{ $t('pages.ai.skill.changeNote') }}
            </label>
            <span
              class="text-muted-foreground text-xs"
              :class="{ 'text-red-500': remarkCount > MAX_REMARK }"
            >
              {{ remarkCount }} / {{ MAX_REMARK }}
            </span>
          </div>
          <TextArea
            id="skill-edit-remark"
            v-model:value="remark"
            class="edit-remark"
            :disabled="loading || loadFailed"
            :maxlength="MAX_REMARK"
            :placeholder="$t('pages.ai.skill.changeNotePlaceholder')"
            :rows="2"
          />
        </div>
      </div>
    </Spin>
  </Modal>
</template>
