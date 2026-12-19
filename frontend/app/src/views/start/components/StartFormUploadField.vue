<script setup lang="ts">
import type { FormAttachment } from '@/api/client';
import type { StartFormNode } from '@/services/start-form';

import { computed, ref } from 'vue';

import { Button, Icon, Loading } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { useMobileApi } from '@/utils/inject';

/**
 * 附件字段：先上传到 `/workflow/form/upload`（落 sys_oss），
 * 表单值只保存 `{ ossId, name, url }`，服务端提交时会校验 ossId 存在且由本人上传。
 */

const props = defineProps<{
  disabled: boolean;
  modelValue: unknown;
  node: StartFormNode;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: unknown] }>();

const api = useMobileApi();
const inputRef = ref<HTMLInputElement>();
const uploading = ref(false);
const uploadError = ref('');

const files = computed<FormAttachment[]>(() =>
  Array.isArray(props.modelValue) ? (props.modelValue as FormAttachment[]) : [],
);
const maxCount = computed(() =>
  typeof props.node.maxCount === 'number' && props.node.maxCount > 0
    ? props.node.maxCount
    : 0,
);
const reached = computed(
  () => maxCount.value > 0 && files.value.length >= maxCount.value,
);

function pick() {
  if (props.disabled || props.node.disabled || uploading.value) return;
  uploadError.value = '';
  inputRef.value?.click();
}

async function onSelected(event: Event) {
  const input = event.target as HTMLInputElement;
  const picked = [...(input.files ?? [])];
  input.value = '';
  if (picked.length === 0) return;
  uploading.value = true;
  uploadError.value = '';
  try {
    const uploaded: FormAttachment[] = [];
    for (const file of picked) {
      if (
        maxCount.value > 0 &&
        files.value.length + uploaded.length >= maxCount.value
      ) {
        break;
      }
      uploaded.push(await api.formUpload(file));
    }
    if (uploaded.length > 0) {
      emit('update:modelValue', [...files.value, ...uploaded]);
    }
  } catch (reason) {
    uploadError.value = errorMessage(reason);
  } finally {
    uploading.value = false;
  }
}

function remove(index: number) {
  if (props.disabled || props.node.disabled) return;
  emit(
    'update:modelValue',
    files.value.filter((_, position) => position !== index),
  );
}
</script>

<template>
  <div class="start-form-upload">
    <input
      ref="inputRef"
      class="start-form-upload__input"
      :accept="node.accept || undefined"
      :disabled="disabled || node.disabled || uploading"
      multiple
      type="file"
      @change="onSelected"
    />
    <Button
      class="start-form-upload__trigger"
      :disabled="disabled || node.disabled || uploading || reached"
      icon="upgrade"
      plain
      size="small"
      type="primary"
      @click="pick"
    >
      {{
        uploading
          ? t('pages.app.start.form.uploading')
          : t('pages.app.start.form.upload')
      }}
    </Button>
    <span v-if="maxCount" class="start-form-upload__count">
      {{ files.length }}/{{ maxCount }}
    </span>
    <div v-if="uploading" class="start-form-upload__loading">
      <Loading size="18px" />
    </div>
    <p v-if="uploadError" class="start-form-upload__error" role="alert">
      {{ uploadError }}
    </p>
    <ul v-if="files.length" class="start-form-upload__list">
      <li v-for="(file, index) in files" :key="`${file.ossId}-${index}`">
        <span class="start-form-upload__name">{{ file.name }}</span>
        <button
          :aria-label="
            t('pages.app.start.form.removeAttachmentAria', {
              name: file.name,
            })
          "
          class="start-form-upload__remove"
          :disabled="disabled || node.disabled"
          type="button"
          @click="remove(index)"
        >
          <Icon name="cross" size="14" />
        </button>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.start-form-upload {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  align-items: center;
}

.start-form-upload__input {
  display: none;
}

.start-form-upload__count {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.start-form-upload__loading {
  display: inline-flex;
  align-items: center;
}

.start-form-upload__error {
  flex-basis: 100%;
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-danger);
}

.start-form-upload__list {
  flex-basis: 100%;
  padding: 0;
  margin: 0;
  list-style: none;
}

.start-form-upload__list li {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  margin-top: var(--mud-space-2);
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.start-form-upload__name {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.start-form-upload__remove {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-tertiary);
  background: none;
  border: 0;
}
</style>
