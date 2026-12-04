<script setup lang="ts">
import type {
  AiKnowledge,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgePayload,
  AiKnowledgeUpdatePayload,
} from '@/api/ai/knowledge/model';

import { ref, watch } from 'vue';

import {
  aiKnowledgeAdd,
  aiKnowledgeEmbeddingModels,
  aiKnowledgeUpdate,
} from '@/api/ai/knowledge';
import { FormInputNumber } from '@/components/global/form';
import { FORM_LABEL_COL } from '@mud/foundation';
import {
  Empty,
  Form,
  FormItem,
  Input,
  message,
  Modal,
  Select,
  Spin,
  TextArea,
} from 'antdv-next';

const props = defineProps<{
  open: boolean;
  record?: AiKnowledge | null;
}>();
const emit = defineEmits<{
  reload: [];
  'update:open': [value: boolean];
}>();

const loading = ref(false);
const saving = ref(false);
const modelOptions = ref<AiKnowledgeEmbeddingModelOption[]>([]);
const formRef = ref();
const formData = ref<AiKnowledgePayload>({
  name: '',
  description: null,
  embeddingModelKey: '',
  chunkTargetChars: null,
  chunkOverlapChars: null,
});

const title = ref('新增知识库');
const embeddingOptions = ref<{ label: string; value: string }[]>([]);

const rules = {
  name: [
    { required: true, message: '请输入知识库名称' },
    { max: 100, message: '知识库名称不能超过 100 个字符' },
  ],
  description: [{ max: 500, message: '知识库描述不能超过 500 个字符' }],
  embeddingModelKey: [{ required: true, message: '请选择 Embedding 模型' }],
};

/** F-33：与后端 Domain/AiKnowledgeChunkSizing 的取值域保持一致，仅用于输入框即时约束 */
const CHUNK_TARGET_MIN = 100;
const CHUNK_TARGET_MAX = 8000;

watch(
  () => props.open,
  async (open) => {
    if (!open) {
      return;
    }
    const record = props.record;
    title.value = record ? '修改知识库' : '新增知识库';
    formData.value = record
      ? {
          name: record.name,
          description: record.description ?? null,
          embeddingModelKey: record.embeddingModelKey,
          chunkTargetChars: record.chunkTargetChars ?? null,
          chunkOverlapChars: record.chunkOverlapChars ?? null,
        }
      : {
          name: '',
          description: null,
          embeddingModelKey: '',
          chunkTargetChars: null,
          chunkOverlapChars: null,
        };
    loading.value = true;
    try {
      modelOptions.value = await aiKnowledgeEmbeddingModels();
      embeddingOptions.value = modelOptions.value.map((model) => ({
        value: model.modelKey,
        label: `${model.displayName}（${model.modelKey}）${model.enabled ? '' : ' · 已停用'}${model.dimension ? ` · ${model.dimension} 维` : ''}`,
      }));
    } catch (caught) {
      message.error(
        caught instanceof Error ? caught.message : '模型选项加载失败',
      );
    } finally {
      loading.value = false;
    }
  },
);

async function handleSubmit() {
  try {
    await formRef.value?.validate();
    saving.value = true;
    const payload = {
      name: formData.value.name.trim(),
      description: formData.value.description?.trim() || null,
      embeddingModelKey: formData.value.embeddingModelKey,
      chunkTargetChars: formData.value.chunkTargetChars ?? null,
      chunkOverlapChars: formData.value.chunkOverlapChars ?? null,
    };
    if (
      props.record &&
      props.record.embeddingModelKey !== payload.embeddingModelKey
    ) {
      const confirmed = await new Promise<boolean>((resolve) => {
        const docCount = props.record?.documentCount ?? 0;
        Modal.confirm({
          title: '更换 Embedding 模型',
          content: `更换后 ${docCount} 篇文档会重置为待索引并重建向量。若知识库已被已发布智能体引用，后端会拒绝更换。是否继续？`,
          okText: '确认更换',
          cancelText: '取消',
          onCancel: () => resolve(false),
          onOk: () => resolve(true),
        });
      });
      if (!confirmed) {
        return;
      }
    }
    if (props.record) {
      const sizingChanged =
        (props.record.chunkTargetChars ?? null) !== payload.chunkTargetChars ||
        (props.record.chunkOverlapChars ?? null) !== payload.chunkOverlapChars;
      if (sizingChanged) {
        const confirmed = await new Promise<boolean>((resolve) => {
          const docCount = props.record?.documentCount ?? 0;
          Modal.confirm({
            title: '修改分块参数',
            content: `修改后 ${docCount} 篇文档会重置为待索引并按新参数重新分段与向量化。是否继续？`,
            okText: '确认修改',
            cancelText: '取消',
            onCancel: () => resolve(false),
            onOk: () => resolve(true),
          });
        });
        if (!confirmed) {
          return;
        }
      }
    }
    if (props.record) {
      const update: AiKnowledgeUpdatePayload = {
        ...payload,
        id: props.record.id,
        version: props.record.version ?? 1,
      };
      await aiKnowledgeUpdate(update);
    } else {
      await aiKnowledgeAdd(payload);
    }
    message.success('保存成功');
    emit('reload');
    emit('update:open', false);
  } catch (caught) {
    if (caught instanceof Error) {
      message.error(caught.message);
    }
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <Modal
    :confirm-loading="saving"
    :open="open"
    :title="title"
    width="640px"
    @cancel="emit('update:open', false)"
    @ok="handleSubmit"
  >
    <Spin :spinning="loading">
      <Form
        ref="formRef"
        :label-col="FORM_LABEL_COL"
        :model="formData"
        :rules="rules"
      >
        <FormItem label="知识库名称" name="name">
          <Input
            v-model:value="formData.name"
            :maxlength="100"
            allow-clear
            placeholder="请输入知识库名称"
          />
        </FormItem>
        <FormItem label="描述" name="description">
          <TextArea
            v-model:value="formData.description"
            :maxlength="500"
            :rows="3"
            allow-clear
            placeholder="说明知识库用途与内容范围"
          />
        </FormItem>
        <FormItem
          label="Embedding 模型"
          name="embeddingModelKey"
          extra="知识库中的文档和检索问题必须使用同一模型向量化；更换模型前会检查是否已被智能体引用。"
        >
          <Select
            v-model:value="formData.embeddingModelKey"
            :options="embeddingOptions"
            :loading="loading"
            allow-clear
            placeholder="请选择向量化模型"
            show-search
            option-filter-prop="label"
          />
          <Empty
            v-if="!loading && embeddingOptions.length === 0"
            :description="false"
            class="py-2"
          >
            <span class="text-muted-foreground text-sm">
              请先在「AI 模型配置」中添加 Embedding 模型。
            </span>
          </Empty>
        </FormItem>
        <div class="text-muted-foreground mb-2 text-xs">
          分块参数（留空表示沿用全局配置）
        </div>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            label="目标字符数"
            name="chunkTargetChars"
            extra="单块目标长度，100~8000"
          >
            <FormInputNumber
              v-model:value="formData.chunkTargetChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="CHUNK_TARGET_MIN"
              :step="50"
              placeholder="沿用全局"
            />
          </FormItem>
          <FormItem
            label="重叠字符数"
            name="chunkOverlapChars"
            extra="相邻块重叠长度，必须小于目标字符数"
          >
            <FormInputNumber
              v-model:value="formData.chunkOverlapChars"
              class="w-full"
              :max="CHUNK_TARGET_MAX"
              :min="0"
              :step="10"
              placeholder="沿用全局"
            />
          </FormItem>
        </div>
      </Form>
    </Spin>
  </Modal>
</template>
