<script setup lang="ts">
import type { ID } from '@/api/common';
import type { DocumentCategory, DocumentItem } from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { documentTagList, documentUpdate } from '@/api/document';
import { useVbenModal } from '@/components';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, Input, message, Select } from 'antdv-next';

interface DocumentEditPayload {
  categories?: DocumentCategory[];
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
const formInstance = ref<FormInstance>();
const formData = ref<{ categoryId: string; name: string; tagIds: string[] }>({
  categoryId: '',
  name: '',
  tagIds: [],
});

const title = computed(() => t('pages.document.list.editDocument'));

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
    // 编辑态回显不依赖首页 100 条：以文档自带标签合并进选项。
    if (editing.value?.tags?.length) {
      mergeTagOptions(editing.value.tags);
    }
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
      : { categoryId: '', name: '', tagIds: [] };
    return null;
  },
  onClosed() {
    formData.value = { categoryId: '', name: '', tagIds: [] };
    formInstance.value?.resetFields();
  },
  onConfirm: handleConfirm,
});

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
  } catch {
    return;
  }
  const current = editing.value;
  if (!current) {
    return;
  }

  modalApi.lock(true);
  try {
    await documentUpdate(current.id, {
      categoryId: formData.value.categoryId,
      id: current.id,
      name: formData.value.name.trim(),
      tagIds: formData.value.tagIds.map(String),
      version: current.version,
    });
    message.success(t('pages.document.list.documentUpdated'));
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
