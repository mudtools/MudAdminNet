<!-- 单据详情弹窗：表单数据页用 formOnly，流程实例页用完整实例详情 -->
<script setup lang="ts">
import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';

import FormDataDetail from './form-data-detail.vue';

interface ModalProps {
  businessId?: string;
  dataId?: string;
  formOnly?: boolean;
  title?: string;
}

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const payload = ref<ModalProps>({});

const visible = computed(() =>
  Boolean(payload.value.businessId || payload.value.dataId),
);

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  fullscreenButton: true,
  onOpenChange(isOpen) {
    if (!isOpen) {
      payload.value = {};
      return null;
    }
    payload.value = (modalApi.getData() as ModalProps) ?? {};
  },
  title: t('pages.workflow.components.formDataDetail.title'),
  width: 960,
});
</script>

<template>
  <BasicModal>
    <div class="max-h-[72vh] overflow-y-auto">
      <FormDataDetail v-if="visible" v-bind="payload" />
    </div>
  </BasicModal>
</template>
