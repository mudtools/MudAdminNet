<script setup lang="ts">
import type { AiSkillUploadResult } from '@/api/ai/skill/model';

import { computed, ref, useTemplateRef, watch } from 'vue';

import { aiSkillUpload } from '@/api/ai/skill';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Alert, Button, Input, Modal } from 'antdv-next';

const props = defineProps<{ open: boolean }>();

const emit = defineEmits<{
  'update:open': [value: boolean];
  uploaded: [result: AiSkillUploadResult];
}>();

const { TextArea } = Input;

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const MAX_ZIP_BYTES = 2 * 1024 * 1024;
const MAX_NOTE = 500;
const RULE_KEYS = [
  'uploadRule1',
  'uploadRule2',
  'uploadRule3',
  'uploadRule4',
  'uploadRule5',
  'uploadRule6',
  'uploadRule7',
  'uploadRule8',
] as const;

const METADATA_KEYS = [
  'uploadMetaVersion',
  'uploadMetaTags',
  'uploadMetaIntents',
  'uploadMetaPriority',
  'uploadMetaBoundTools',
  'uploadMetaRequiredPermissions',
  'uploadMetaMcpServerIds',
  'uploadMetaVariables',
] as const;

const visible = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});

const { copy } = useClipboard({ legacy: true });

const fileInputRef = useTemplateRef<HTMLInputElement>('fileInputRef');
const selectedFile = ref<File | null>(null);
const remark = ref('');
const saving = ref(false);
const errorText = ref('');
const example = computed(() => t('pages.ai.skill.uploadExampleContent'));

function resetState() {
  selectedFile.value = null;
  remark.value = '';
  saving.value = false;
  errorText.value = '';
  if (fileInputRef.value) {
    fileInputRef.value.value = '';
  }
}

watch(
  () => props.open,
  (open) => {
    if (open) {
      resetState();
    }
  },
);

function chooseFile() {
  fileInputRef.value?.click();
}

function validateFile(file: File): string {
  if (!file.name.toLowerCase().endsWith('.zip')) {
    return t('pages.ai.skill.uploadOnlyZip');
  }
  if (file.size > MAX_ZIP_BYTES) {
    return t('pages.ai.skill.uploadTooLarge', { max: '2 MB' });
  }
  return '';
}

function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0] ?? null;
  errorText.value = '';
  if (!file) {
    selectedFile.value = null;
    return;
  }
  const validation = validateFile(file);
  if (validation) {
    selectedFile.value = null;
    input.value = '';
    errorText.value = validation;
    window.message.warning(validation);
    return;
  }
  selectedFile.value = file;
}

function clearFile() {
  selectedFile.value = null;
  if (fileInputRef.value) {
    fileInputRef.value.value = '';
  }
}

async function copyExample() {
  await copy(example.value);
  window.message.success(t('pages.ai.skill.copied'));
}

function successText(result: AiSkillUploadResult) {
  if (!result.created) {
    return t('pages.ai.skill.uploadIdempotent', { version: result.versionNo });
  }
  if (result.versionNo === 1) {
    return t('pages.ai.skill.uploadCreatedNewSkill', {
      version: result.versionNo,
    });
  }
  return t('pages.ai.skill.uploadCreatedVersion', {
    version: result.versionNo,
  });
}

async function submit() {
  if (saving.value) {
    return;
  }
  const file = selectedFile.value;
  if (!file) {
    const validation = t('pages.ai.skill.uploadEmpty');
    errorText.value = validation;
    window.message.warning(validation);
    return;
  }
  const validation = validateFile(file);
  if (validation) {
    errorText.value = validation;
    window.message.warning(validation);
    return;
  }
  errorText.value = '';
  saving.value = true;
  try {
    const result = await aiSkillUpload(file, remark.value);
    window.message.success(successText(result));
    emit('uploaded', result);
    visible.value = false;
  } catch (error) {
    errorText.value =
      error instanceof Error ? error.message : t('pages.ai.skill.uploadFailed');
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <Modal
    v-model:open="visible"
    :confirm-loading="saving"
    :ok-text="$t('pages.ai.skill.upload')"
    :title="$t('pages.ai.skill.uploadTitle')"
    :width="720"
    @ok="submit"
  >
    <div class="flex max-h-[68vh] flex-col gap-4 overflow-auto pt-2 text-sm">
      <Alert
        :message="$t('pages.ai.skill.uploadConfirmContent')"
        show-icon
        type="info"
      />
      <Alert v-if="errorText" :message="errorText" show-icon type="warning" />

      <div class="flex flex-col gap-2">
        <div class="font-medium">
          {{ $t('pages.ai.skill.uploadFileLabel') }}
        </div>
        <input
          ref="fileInputRef"
          accept=".zip,application/zip"
          class="hidden"
          type="file"
          @change="handleFileChange"
        />
        <button
          class="upload-dropzone flex flex-col items-center gap-1 rounded-lg border border-dashed px-4 py-5 text-center"
          type="button"
          @click="chooseFile"
        >
          <span class="text-sm font-medium">
            {{ $t('pages.ai.skill.uploadChooseFile') }}
          </span>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.uploadDropHint') }}
          </span>
        </button>
        <div
          v-if="selectedFile"
          class="upload-selected flex items-center gap-2 rounded border px-3 py-2 text-xs"
        >
          <span class="min-w-0 flex-1 truncate font-mono">
            {{ selectedFile.name }}
          </span>
          <span class="text-muted-foreground">
            {{ (selectedFile.size / 1024).toFixed(1) }} KB
          </span>
          <Button size="small" @click="clearFile">
            {{ $t('pages.ai.skill.uploadClearFile') }}
          </Button>
        </div>
      </div>

      <div class="flex flex-col gap-1">
        <div class="flex items-center justify-between">
          <label class="font-medium" for="skill-upload-remark">
            {{ $t('pages.ai.skill.changeNote') }}
          </label>
          <span
            class="text-muted-foreground text-xs"
            :class="{ 'text-red-500': remark.length > MAX_NOTE }"
          >
            {{ remark.length }} / {{ MAX_NOTE }}
          </span>
        </div>
        <TextArea
          id="skill-upload-remark"
          v-model:value="remark"
          class="edit-remark"
          :maxlength="MAX_NOTE"
          :placeholder="$t('pages.ai.skill.changeNotePlaceholder')"
          :rows="2"
        />
      </div>

      <div class="flex flex-col gap-2 rounded border p-3">
        <div class="font-medium">
          {{ $t('pages.ai.skill.uploadMetaTitle') }}
        </div>
        <p class="text-muted-foreground text-xs">
          {{ $t('pages.ai.skill.uploadMetaHint') }}
        </p>
        <ul class="text-muted-foreground list-disc space-y-1 pl-5 text-xs">
          <li v-for="key in METADATA_KEYS" :key="key">
            {{ $t(`pages.ai.skill.${key}`) }}
          </li>
        </ul>
      </div>

      <div class="flex flex-col gap-2 rounded border p-3">
        <div class="font-medium">
          {{ $t('pages.ai.skill.uploadGuideTitle') }}
        </div>
        <ul class="text-muted-foreground list-disc space-y-1 pl-5 text-xs">
          <li v-for="key in RULE_KEYS" :key="key">
            {{ $t(`pages.ai.skill.${key}`) }}
          </li>
        </ul>
      </div>

      <div class="flex flex-col gap-2 rounded border p-3">
        <div class="flex items-center justify-between">
          <div class="font-medium">
            {{ $t('pages.ai.skill.uploadExampleTitle') }}
          </div>
          <Button size="small" @click="copyExample">
            {{ $t('pages.ai.skill.copyExample') }}
          </Button>
        </div>
        <pre
          class="upload-example bg-muted max-h-56 overflow-auto rounded p-2 font-mono text-xs whitespace-pre-wrap"
          >{{ example }}</pre>
      </div>
    </div>
  </Modal>
</template>
