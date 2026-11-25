<!-- 版本迁移：把运行中实例的待办迁移到同一流程编码的另一个已发布版本 -->
<script setup lang="ts">
import type {
  FlowMigrateInfo,
  FlowMigrateNode,
  FlowMigrateReqData,
} from '@/api/workflow/instance/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { getMigrateInfo, migrateInstance } from '@/api/workflow/instance';
import { useVbenModal } from '@/components';
import {
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

interface FormData {
  instanceId?: string;
  message?: string;
  nodeMapping: Record<string, string>;
  targetDefinitionId?: string;
}

function getDefaultValues(): FormData {
  return {
    instanceId: undefined,
    message: '',
    nodeMapping: {},
    targetDefinitionId: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const migrateInfo = ref<FlowMigrateInfo>();
let loadRequestSeq = 0;

const formRules = ref<AntdFormRules<FormData>>({
  targetDefinitionId: [{ message: '请选择目标版本', required: true }],
});

const versionOptions = computed(() =>
  (migrateInfo.value?.versions ?? []).map((item) => ({
    label: `版本 ${item.version ?? item.definitionId}${item.flowName ? ` · ${item.flowName}` : ''}`,
    value: item.definitionId,
  })),
);

const selectedVersion = computed(() =>
  migrateInfo.value?.versions.find(
    (item) =>
      String(item.definitionId) === String(formData.value.targetDefinitionId),
  ),
);

/** 目标版本节点选项（仅审批/办理节点，由后端过滤） */
function targetNodeOptions(): { label: string; value: string }[] {
  return (selectedVersion.value?.nodes ?? []).map((node) => ({
    label: node.nodeName ?? node.nodeCode,
    value: node.nodeCode,
  }));
}

/** 切换目标版本时重置映射：目标版本存在同编码节点则默认选中，否则留空待手工选择 */
watch(selectedVersion, (version) => {
  if (!version) {
    formData.value.nodeMapping = {};
    return;
  }
  const mapping: Record<string, string> = {};
  for (const node of migrateInfo.value?.nodes ?? []) {
    if (version.nodes.some((item) => item.nodeCode === node.nodeCode)) {
      mapping[node.nodeCode] = node.nodeCode;
    }
  }
  formData.value.nodeMapping = mapping;
});

const [BasicModal, modalApi] = useVbenModal({
  title: '迁移流程版本',
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onCancel: handleCancel,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      ++loadRequestSeq;
      return null;
    }
    const current = ++loadRequestSeq;
    modalApi.modalLoading(true);
    migrateInfo.value = undefined;
    formData.value = getDefaultValues();
    formInstance.value?.resetFields();
    try {
      const { id } = modalApi.getData() as { id: string };
      formData.value.instanceId = String(id);
      const result = await getMigrateInfo(String(id));
      if (current === loadRequestSeq) {
        migrateInfo.value = result;
      }
    } finally {
      if (current === loadRequestSeq) {
        modalApi.modalLoading(false);
      }
    }
    return null;
  },
});

function handleCancel() {
  ++loadRequestSeq;
  modalApi.close();
  formData.value = getDefaultValues();
  migrateInfo.value = undefined;
  formInstance.value?.resetFields();
}

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const pendingNodes: FlowMigrateNode[] = migrateInfo.value?.nodes ?? [];
    if (
      pendingNodes.some((node) => !formData.value.nodeMapping[node.nodeCode])
    ) {
      window.message.warning('请为每个待办节点选择目标节点');
      return;
    }
    const data: FlowMigrateReqData = {
      instanceId: formData.value.instanceId!,
      message: formData.value.message,
      nodeMapping: { ...formData.value.nodeMapping },
      targetDefinitionId: formData.value.targetDefinitionId!,
    };
    await migrateInstance(data);
    emit('reload');
    handleCancel();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.modalLoading(false);
  }
}
</script>

<template>
  <BasicModal>
    <Form layout="vertical" ref="formInstance" :model="formData">
      <FormItem
        label="目标版本（同一流程编码的已发布版本）"
        name="targetDefinitionId"
        :rules="formRules.targetDefinitionId"
      >
        <Select
          class="w-full"
          :options="versionOptions"
          placeholder="请选择目标版本"
          v-model:value="formData.targetDefinitionId"
        />
      </FormItem>
      <template v-if="selectedVersion">
        <FormItem
          v-for="node in migrateInfo?.nodes ?? []"
          :key="node.nodeCode"
          :label="`待办节点【${node.nodeName ?? node.nodeCode}】迁移到`"
          :name="['nodeMapping', node.nodeCode]"
        >
          <Select
            class="w-full"
            :options="targetNodeOptions()"
            placeholder="请选择目标节点"
            v-model:value="formData.nodeMapping[node.nodeCode]"
          />
        </FormItem>
      </template>
      <FormItem label="迁移说明" name="message">
        <TextArea class="w-full" v-model:value="formData.message" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
