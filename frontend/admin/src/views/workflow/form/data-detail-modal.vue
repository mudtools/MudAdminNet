<!-- 单据只读详情：基础信息 + 在线表单只读渲染（表单内容随详情返回） -->
<script setup lang="ts">
import type { FlowFormDataDetailVo } from '@/api/workflow/form-data/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { flowFormDataDetail } from '@/api/workflow/form-data';
import { useVbenModal } from '@/components';
import { DictEnum } from '@/constants';
import { getDictOptions } from '@/utils/dict';
import { Alert, Descriptions, Spin } from 'antdv-next';

import FormRender from '../components/form-render.vue';

interface ModalProps {
  businessId: string;
  dataId: string;
}

const statusOptions = getDictOptions(DictEnum.WF_BUSINESS_STATUS);

const dataId = ref('');
const businessId = ref('');
const loading = ref(false);
const error = ref('');
const detail = ref<FlowFormDataDetailVo>();

const formData = computed<Record<string, any>>(
  () => (detail.value?.data as Record<string, any>) ?? {},
);

const statusLabel = computed(
  () =>
    statusOptions.find((item) => item.value === detail.value?.status)?.label ??
    detail.value?.status ??
    '-',
);

const basicItems = computed<DescriptionsProps['items']>(() => [
  { label: '业务单号', children: detail.value?.businessId || businessId.value },
  { label: '业务标题', children: detail.value?.businessTitle || '-' },
  {
    label: '归属表单',
    children: detail.value?.form?.formName
      ? `${detail.value.form.formName}（${detail.value.formCode ?? '-'} · V${detail.value.formVersion ?? '-'}）`
      : (detail.value?.formCode ?? '-'),
  },
  { label: '申请人', children: detail.value?.createByName || '-' },
  { label: '流程状态', children: statusLabel.value },
  { label: '当前节点', children: detail.value?.nodeName || '-' },
  { label: '提交时间', children: detail.value?.createTime || '-' },
  { label: '实例编号', children: detail.value?.instanceId ?? '-' },
]);

let loadToken = 0;

async function load(id: string) {
  const token = ++loadToken;
  loading.value = true;
  error.value = '';
  detail.value = undefined;
  try {
    const result = await flowFormDataDetail(id);
    if (token === loadToken) {
      detail.value = result;
    }
  } catch (err) {
    if (token === loadToken) {
      error.value = err instanceof Error ? err.message : '单据详情加载失败';
    }
  } finally {
    if (token === loadToken) {
      loading.value = false;
    }
  }
}

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  fullscreenButton: true,
  onOpenChange(isOpen) {
    if (!isOpen) {
      ++loadToken;
      dataId.value = '';
      businessId.value = '';
      detail.value = undefined;
      error.value = '';
      return null;
    }
    const data = modalApi.getData() as ModalProps;
    dataId.value = String(data.dataId);
    businessId.value = data.businessId;
    void load(String(data.dataId));
  },
  title: '单据详情',
  width: 960,
});
</script>

<template>
  <BasicModal>
    <div class="max-h-[72vh] overflow-y-auto p-1">
      <div v-if="loading" class="flex justify-center py-12">
        <Spin />
      </div>
      <Alert v-else-if="error" type="error" show-icon :message="error" />
      <div v-else-if="detail" class="flex flex-col gap-4">
        <Descriptions bordered :column="2" :items="basicItems" size="small" />
        <div class="flex flex-col gap-2">
          <div class="text-base font-medium">表单内容</div>
          <div v-if="detail.form?.formContent" class="rounded-md border p-3">
            <FormRender
              disabled
              :content="detail.form.formContent"
              :model-value="formData"
            />
          </div>
          <div
            v-else
            class="text-muted-foreground rounded-md border border-dashed px-4 py-6 text-center text-sm"
          >
            该单据没有在线表单内容，请到流程实例中查看业务页面
          </div>
        </div>
      </div>
    </div>
  </BasicModal>
</template>
