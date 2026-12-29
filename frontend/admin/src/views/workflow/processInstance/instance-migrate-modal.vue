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
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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
const openError = ref('');
const formRules = ref<AntdFormRules<FormData>>({
  targetDefinitionId: [
    {
      message: t('pages.workflow.processInstance.selectTargetVersion'),
      required: true,
    },
  ],
});

const versionOptions = computed(() =>
  (migrateInfo.value?.versions ?? []).map((item) => ({
    label: `${t('pages.workflow.processInstance.versionLabel')} ${item.version ?? item.definitionId}${item.flowName ? ` · ${item.flowName}` : ''}`,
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

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.processInstance.loadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.processInstance.migrateTitle'),
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onCancel: handleCancel,
  onOpenChange(isOpen) {
    openError.value = '';
    migrateInfo.value = undefined;
    formData.value = getDefaultValues();
    formInstance.value?.resetFields();
    return openTask.run(isOpen, async (isCurrent) => {
      const { id } = modalApi.getData() as { id: string };
      formData.value.instanceId = String(id);
      const result = await getMigrateInfo(String(id));
      if (!isCurrent()) return;
      migrateInfo.value = result;
    });
  },
});

function handleCancel() {
  modalApi.close();
  formData.value = getDefaultValues();
  migrateInfo.value = undefined;
  formInstance.value?.resetFields();
}

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
    const pendingNodes: FlowMigrateNode[] = migrateInfo.value?.nodes ?? [];
    if (
      pendingNodes.some((node) => !formData.value.nodeMapping[node.nodeCode])
    ) {
      window.message.warning(
        t('pages.workflow.processInstance.selectNodeForEach'),
      );
      return;
    }
    if (!formData.value.instanceId || !formData.value.targetDefinitionId) {
      return;
    }
    const data: FlowMigrateReqData = {
      instanceId: formData.value.instanceId,
      message: formData.value.message,
      nodeMapping: { ...formData.value.nodeMapping },
      targetDefinitionId: formData.value.targetDefinitionId,
    };
    await migrateInstance(data);
    emit('reload');
    handleCancel();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.processInstance.saveFailed'),
    );
  } finally {
    modalApi.modalLoading(false);
  }
}
</script>

<template>
  <BasicModal>
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
    <Form layout="vertical" ref="formInstance" :model="formData">
      <FormItem
        :label="$t('pages.workflow.processInstance.targetVersionLabel')"
        name="targetDefinitionId"
        :rules="formRules.targetDefinitionId"
      >
        <Select
          class="w-full"
          :options="versionOptions"
          :placeholder="
            $t('pages.workflow.processInstance.targetVersionPlaceholder')
          "
          v-model:value="formData.targetDefinitionId"
        />
      </FormItem>
      <template v-if="selectedVersion">
        <FormItem
          v-for="node in migrateInfo?.nodes ?? []"
          :key="node.nodeCode"
          :label="
            $t('pages.workflow.processInstance.nodeMappingLabel', {
              name: node.nodeName ?? node.nodeCode,
            })
          "
          :name="['nodeMapping', node.nodeCode]"
        >
          <Select
            class="w-full"
            :options="targetNodeOptions()"
            :placeholder="
              $t('pages.workflow.processInstance.targetNodePlaceholder')
            "
            v-model:value="formData.nodeMapping[node.nodeCode]"
          />
        </FormItem>
      </template>
      <FormItem
        :label="$t('pages.workflow.processInstance.migrateMessage')"
        name="message"
      >
        <TextArea class="w-full" v-model:value="formData.message" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
