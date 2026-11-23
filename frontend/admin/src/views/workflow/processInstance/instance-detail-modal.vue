<!-- 实例行「单据详情」弹窗：按 businessId 组装只读单据 -->
<script setup lang="ts">
import { ref } from 'vue';

import { useVbenModal } from '@/components';

import FormDataDetail from '../components/form-data-detail.vue';

interface ModalProps {
  businessId: string;
  title?: string;
}

const businessId = ref('');
const detailTitle = ref('');

const [BasicModal, modalApi] = useVbenModal({
  title: '单据详情',
  width: 960,
  footer: false,
  fullscreenButton: true,
  onOpenChange(isOpen) {
    if (!isOpen) {
      businessId.value = '';
      detailTitle.value = '';
      return null;
    }
    const data = modalApi.getData() as ModalProps;
    businessId.value = data.businessId;
    detailTitle.value = data.title ?? '';
  },
});
</script>

<template>
  <BasicModal>
    <div class="max-h-[72vh] overflow-y-auto">
      <FormDataDetail
        v-if="businessId"
        :business-id="businessId"
        :title="detailTitle"
      />
    </div>
  </BasicModal>
</template>
