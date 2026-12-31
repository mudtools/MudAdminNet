<!--
  在线表单发起独立页视图：与业务表单（如请假）统一为居中卡片整页，不再使用右侧抽屉。
  - 进入即按 definitionId 加载流程定义与在线表单详情；含流程标题、动态表单、抄送、附件
  - 底部操作为「取消 / 保存草稿 / 发起」；成功后停留本页展示成功态，可再发起或返回列表
-->
<script setup lang="ts">
import { ref, useTemplateRef } from 'vue';

import { Alert, Button, Input, Result, Spin, Tag } from 'antdv-next';

import { useWorkflowContext } from '../context.js';
import WorkflowAttachmentCopy from '../task/WorkflowAttachmentCopy.vue';
import StartDraftPrompt from './components/StartDraftPrompt.vue';
import StartFlowPreview from './components/StartFlowPreview.vue';
import { useOnlineStart } from './composables/use-online-start.js';
import FormRender from './FormRender.vue';

const props = withDefaults(
  defineProps<{
    definitionId: string;
    /** 外部（页面 footer）承载操作按钮时置真，隐藏卡片内自带的按钮行 */
    externalFooter?: boolean;
    /** 是否渲染内部标题；宿主已提供页面标题时关闭，避免标题重复 */
    showHeading?: boolean;
    /** 内部标题文案（showHeading 为真时生效） */
    title?: string;
  }>(),
  { externalFooter: false, showHeading: true },
);

const emit = defineEmits<{ cancel: [] }>();

const context = useWorkflowContext();
const attachmentsRef = ref<InstanceType<typeof WorkflowAttachmentCopy>>();
const renderRef = useTemplateRef<InstanceType<typeof FormRender>>('renderRef');

const {
  actionsVisible,
  businessTitle,
  cancel,
  canViewTaskList,
  continueDraft,
  copyUsers,
  definition,
  draft,
  draftMode,
  draftOpen,
  draftStale,
  fieldPermissions,
  files,
  formVo,
  headingText,
  initialData,
  loadError,
  loading,
  markDirty,
  previewOpen,
  restart,
  restartDraft,
  restoredFromDraft,
  saveDraftNow,
  submit,
  submitError,
  submitting,
  success,
} = useOnlineStart({
  attachments: () => attachmentsRef.value,
  context,
  definitionId: () => props.definitionId,
  onCancel: () => emit('cancel'),
  renderer: () => renderRef.value,
  title: () => props.title,
});

defineExpose({ actionsVisible, cancel, saveDraftNow, submit, submitting });
</script>

<template>
  <div class="mx-auto max-w-3xl space-y-4">
    <div v-if="showHeading">
      <h2 class="m-0 text-lg font-semibold">{{ headingText }}</h2>
      <p class="text-muted-foreground mt-1 mb-0 text-sm">
        填写表单信息并提交，提交后按流程流转。
      </p>
    </div>

    <Spin :spinning="loading">
      <Alert v-if="loadError" :message="loadError" show-icon type="error" />

      <Result
        v-else-if="success"
        status="success"
        :sub-title="`实例号 ${success.instanceId} · ${businessTitle}`"
        title="发起成功"
      >
        <template #extra>
          <Button
            v-if="canViewTaskList"
            type="primary"
            @click="context.openTaskList?.('waiting')"
          >
            查看待办
          </Button>
          <Button
            :type="canViewTaskList ? 'default' : 'primary'"
            @click="restart"
          >
            再发起一条
          </Button>
          <Button type="text" @click="cancel">返回列表</Button>
        </template>
      </Result>

      <div
        v-else-if="formVo"
        class="rounded-lg border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)] p-5"
      >
        <div class="text-muted-foreground mb-3 flex items-center gap-2 text-xs">
          <span class="text-foreground text-sm font-medium">{{
            definition?.flowName
          }}</span>
          <Tag v-if="formVo.version">{{ formVo.version }}</Tag>
          <Tag>在线表单</Tag>
          <span v-if="definition?.categoryName">{{
            definition.categoryName
          }}</span>
          <div class="flex-1" />
          <Button size="small" type="link" @click="previewOpen = true"
            >流程预览</Button
          >
        </div>

        <Alert
          v-if="submitError"
          :message="submitError"
          show-icon
          type="error"
          class="mb-3"
        />

        <div class="mb-4">
          <div class="text-muted-foreground mb-1 text-sm">
            <span class="text-destructive mr-1">*</span>流程标题
            <span
              v-if="restoredFromDraft"
              class="text-muted-foreground ml-2 text-xs"
            >
              已恢复本地草稿
            </span>
          </div>
          <Input
            v-model:value="businessTitle"
            allow-clear
            :maxlength="1000"
            placeholder="请输入流程标题"
            @update:value="markDirty"
          />
        </div>

        <FormRender
          ref="renderRef"
          :content="formVo.formContent"
          :field-permissions="fieldPermissions"
          :model-value="initialData"
          @change="markDirty"
        />

        <div class="mt-4">
          <WorkflowAttachmentCopy
            ref="attachmentsRef"
            v-model:copy-users="copyUsers"
            v-model:files="files"
            :disabled="submitting"
            show-copy
            @validation-error="submitError = $event"
          />
        </div>

        <div v-if="!externalFooter" class="mt-6 flex justify-end gap-2">
          <Button :disabled="submitting" @click="cancel">取消</Button>
          <Button :disabled="submitting" @click="saveDraftNow">保存草稿</Button>
          <Button type="primary" :loading="submitting" @click="submit"
            >发起</Button
          >
        </div>
      </div>

      <Alert
        v-else-if="!loading"
        message="该流程未绑定可发起的在线表单，请联系管理员。"
        show-icon
        type="info"
      />
    </Spin>

    <StartDraftPrompt
      :mode="draftMode"
      :open="draftOpen"
      :stale="draftStale"
      :title="draft?.title || ''"
      :updated-at="draft?.updatedAt ?? 0"
      @continue="continueDraft"
      @discard="restartDraft"
      @restart="restartDraft"
      @update:open="draftOpen = $event"
    />

    <StartFlowPreview
      v-model:open="previewOpen"
      :definition-id="definition ? String(definition.definitionId) : undefined"
    />
  </div>
</template>
