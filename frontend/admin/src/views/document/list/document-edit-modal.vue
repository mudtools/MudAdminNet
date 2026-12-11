<script setup lang="ts">
import type { ID } from '@/api/common';
import type {
  DocumentCategory,
  DocumentItem,
  DocumentPolicy,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  documentPolicy,
  documentTagList,
  documentUpdate,
  documentUpload,
} from '@/api/document';
import { useVbenModal } from '@/components';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { errorMessage, formatFileSize } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Form, FormItem, Input, message, Select } from 'antdv-next';

interface DocumentEditPayload {
  categories?: DocumentCategory[];
  defaultCategoryId?: string;
  defaultTagIds?: string[];
  record?: DocumentItem | null;
  tagOptions?: { label: string; value: string }[];
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const editing = ref<DocumentItem | null>(null);
const categories = ref<DocumentCategory[]>([]);
const tagOptions = ref<{ label: string; value: string }[]>([]);
const tagLoading = ref(false);
const policy = ref<DocumentPolicy>();
const selectedFile = ref<File | null>(null);
const fileInputRef = ref<HTMLInputElement>();
const formInstance = ref<FormInstance>();
const formData = ref<{ categoryId: string; name: string; tagIds: string[] }>({
  categoryId: '',
  name: '',
  tagIds: [],
});

const title = computed(() =>
  editing.value
    ? t('pages.document.list.editDocument')
    : t('pages.document.list.uploadDocument'),
);

/** 上传控件 accept：白名单为空表示后端仅按内置 MIME 表校验，不做前端预检。 */
const acceptTypes = computed(() => {
  const allowed = policy.value?.allowedExtensions ?? [];
  return allowed.length > 0 ? allowed.join(',') : undefined;
});

const rules = {
  categoryId: [
    {
      required: true,
      message: t('pages.document.list.selectCategoryRequired'),
    },
  ],
  name: [{ required: true, message: t('pages.document.list.nameRequired') }],
};

/** 已选项始终合并本地初始选项；搜索结果只覆盖远端部分，避免选中后标签名丢失。 */
const tagSelectOptions = computed(() => {
  const merged = new Map(tagOptions.value.map((item) => [item.value, item]));
  return [...merged.values()];
});

function mergeTagOptions(tags: { id: ID; name: string }[]) {
  const merged = new Map(tagOptions.value.map((item) => [item.value, item]));
  for (const tag of tags) {
    merged.set(String(tag.id), { label: tag.name, value: String(tag.id) });
  }
  tagOptions.value = [...merged.values()];
}

async function handleTagSearch(keyword: string) {
  const trimmed = keyword.trim();
  if (!trimmed) {
    return;
  }
  tagLoading.value = true;
  try {
    const result = await documentTagList({
      keyword: trimmed,
      pageNum: 1,
      pageSize: 50,
    });
    mergeTagOptions(result?.rows ?? []);
  } catch {
    // 搜索失败保留现有选项，不阻塞编辑。
  } finally {
    tagLoading.value = false;
  }
}

async function loadPolicy() {
  try {
    policy.value = await documentPolicy();
  } catch {
    // 策略获取失败不阻塞上传；超限仍由后端校验兜底。
  }
}

/** 上传前预检：非法类型/超限在选择阶段即提示，避免整份文件上传后才被服务端拒绝。 */
function checkUploadPolicy(file: File): boolean {
  const allowed = policy.value?.allowedExtensions ?? [];
  const suffix =
    `.${file.name.includes('.') ? file.name.split('.').pop()! : ''}`.toLowerCase();
  if (allowed.length > 0 && !allowed.includes(suffix)) {
    message.error(
      t('pages.document.list.unsupportedType', {
        suffix: suffix || t('pages.document.list.noExtension'),
      }),
    );
    return false;
  }
  const maxBytes = Number(policy.value?.maxUploadBytes) || 0;
  if (maxBytes > 0 && file.size > maxBytes) {
    message.error(
      t('pages.document.list.fileSizeExceeded', {
        size: formatFileSize(maxBytes),
      }),
    );
    return false;
  }
  if (file.size <= 0) {
    message.error(t('pages.document.list.emptyFileNotAllowed'));
    return false;
  }
  return true;
}

const [BasicModal, modalApi] = useVbenModal({
  width: 560,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentEditPayload>();
    categories.value = data.categories ?? [];
    tagOptions.value = data.tagOptions ?? [];
    editing.value = data.record ?? null;
    selectedFile.value = null;
    // 编辑态回显不依赖首页 100 条：以文档自带标签合并进选项。
    if (editing.value?.tags?.length) {
      mergeTagOptions(editing.value.tags);
    }
    void loadPolicy();
    formData.value = editing.value
      ? {
          categoryId: String(editing.value.categoryId),
          name: editing.value.name,
          tagIds: [
            ...(editing.value.tagIds ??
              editing.value.tags?.map((tag) => String(tag.id)) ??
              []),
          ],
        }
      : {
          categoryId: data.defaultCategoryId || categories.value[0]?.id || '',
          name: '',
          tagIds: [...(data.defaultTagIds ?? [])],
        };
    return null;
  },
  onClosed() {
    formData.value = { categoryId: '', name: '', tagIds: [] };
    selectedFile.value = null;
    formInstance.value?.resetFields();
  },
  onConfirm: handleConfirm,
});

function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) {
    return;
  }
  if (!checkUploadPolicy(file)) {
    input.value = '';
    selectedFile.value = null;
    return;
  }
  selectedFile.value = file;
  if (!formData.value.name.trim()) {
    formData.value.name = file.name.replace(/\.[^.]+$/, '');
  }
}

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
  } catch {
    return;
  }
  if (!editing.value && !selectedFile.value) {
    message.error(t('pages.document.list.selectFileRequired'));
    return;
  }

  modalApi.lock(true);
  try {
    if (editing.value) {
      await documentUpdate(editing.value.id, {
        categoryId: formData.value.categoryId,
        id: editing.value.id,
        name: formData.value.name.trim(),
        tagIds: formData.value.tagIds.map(String),
        version: editing.value.version,
      });
      message.success(t('pages.document.list.documentUpdated'));
    } else if (selectedFile.value) {
      await documentUpload({
        categoryId: formData.value.categoryId,
        file: selectedFile.value,
        name: formData.value.name.trim(),
        tagIds: formData.value.tagIds.map(String),
      });
      message.success(t('pages.document.list.uploadSuccess'));
    }
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.list.saveFailed')));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <Form
      ref="formInstance"
      :label-col="FORM_LABEL_COL"
      :model="formData"
      :rules="rules"
    >
      <FormItem v-if="!editing" :label="$t('pages.document.list.file')">
        <input
          ref="fileInputRef"
          class="hidden"
          :accept="acceptTypes"
          type="file"
          @change="handleFileChange"
        />
        <Button @click="fileInputRef?.click()">
          {{ $t('pages.document.list.selectFile') }}
        </Button>
        <div v-if="selectedFile" class="mt-2 text-sm">
          {{ selectedFile.name }} · {{ formatFileSize(selectedFile.size) }}
        </div>
      </FormItem>
      <FormItem :label="$t('pages.document.list.name')" name="name">
        <Input v-model:value="formData.name" allow-clear :maxlength="255" />
      </FormItem>
      <FormItem :label="$t('pages.document.list.category')" name="categoryId">
        <DocumentCategorySelect
          v-model:value="formData.categoryId"
          :categories="categories"
          :placeholder="$t('pages.document.list.selectCategoryPlaceholder')"
        />
      </FormItem>
      <FormItem :label="$t('pages.document.list.tags')" name="tagIds">
        <Select
          v-model:value="formData.tagIds"
          allow-clear
          class="w-full"
          :filter-option="false"
          :loading="tagLoading"
          mode="multiple"
          :options="tagSelectOptions"
          option-filter-prop="label"
          :placeholder="$t('pages.document.list.tagPlaceholder')"
          show-search
          @search="handleTagSearch"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
