<script setup lang="ts">
import type {
  DocumentTag,
  DocumentTagPayload,
  DocumentTagUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { documentTagCreate, documentTagUpdate } from '@/api/document';
import { useVbenModal } from '@/components';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { ColorPicker, Form, FormItem, Input, message } from 'antdv-next';

interface DocumentTagPayloadData {
  record?: DocumentTag | null;
}

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const editing = ref<DocumentTag | null>(null);
const formInstance = ref<FormInstance>();
const formData = ref<DocumentTagPayload>({ color: '#1677ff', name: '' });

const title = computed(() =>
  editing.value
    ? t('pages.document.tag.editTag')
    : t('pages.document.tag.addTag'),
);

const rules = {
  color: [{ required: true, message: t('pages.document.tag.colorRequired') }],
  name: [
    { required: true, message: t('pages.document.tag.nameRequired') },
    { max: 50, message: t('pages.document.tag.nameMax') },
  ],
};

const [BasicModal, modalApi] = useVbenModal({
  width: 480,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentTagPayloadData>();
    editing.value = data.record ?? null;
    formData.value = editing.value
      ? { color: editing.value.color, name: editing.value.name }
      : { color: '#1677ff', name: '' };
    return null;
  },
  onClosed() {
    formData.value = { color: '#1677ff', name: '' };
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
  modalApi.lock(true);
  try {
    const payload: DocumentTagPayload = {
      color: formData.value.color,
      name: formData.value.name.trim(),
    };
    if (editing.value) {
      const update: DocumentTagUpdatePayload = {
        ...payload,
        id: editing.value.id,
      };
      await documentTagUpdate(editing.value.id, update);
    } else {
      await documentTagCreate(payload);
    }
    message.success(t('pages.document.tag.saveSuccess'));
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.tag.saveFailed')));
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
      <FormItem :label="$t('pages.document.tag.name')" name="name">
        <Input v-model:value="formData.name" allow-clear :maxlength="50" />
      </FormItem>
      <FormItem :label="$t('pages.document.tag.color')" name="color">
        <ColorPicker v-model:value="formData.color" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
