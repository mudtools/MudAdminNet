<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';
import type { ID } from '@/api/common';
import type { FormInstance } from 'antdv-next';

import type { ModelDrawerContext } from './composables/model-drawer-context';

import { computed, h, provide, reactive, ref } from 'vue';

import { aiModelAdd, aiModelInfo, aiModelUpdate } from '@/api/ai/model';
import { useVbenDrawer } from '@/components';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { ThunderboltOutlined } from '@antdv-next/icons';
import { FORM_LABEL_COL } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { Form } from 'antdv-next';

import AiModelPresetPanel from './ai-model-preset-panel.vue';
import ModelConnectionSection from './components/ModelConnectionSection.vue';
import ModelGovernanceSection from './components/ModelGovernanceSection.vue';
import ModelRuntimeSection from './components/ModelRuntimeSection.vue';
import { MODEL_DRAWER_KEY } from './composables/model-drawer-context';
import { useModelDrawerForm } from './composables/use-model-drawer-form';
import { useModelOptions } from './composables/use-model-options';
import {
  createAiModelFormValues,
  normalizeAiModelFormValues,
  normalizeFallbackChain,
} from './model';
import { presetModelsOfType } from './provider-presets';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const isUpdate = ref(false);
const formInstance = ref<FormInstance>();
const presetPanelOpen = ref(false);

// 表单状态/联动与选项目录分别由两个 composable 承担，壳只装配并提供上下文
const formApi = useModelDrawerForm({ formInstance, isUpdate });
const options = useModelOptions(formApi.form);
provide(
  MODEL_DRAWER_KEY,
  reactive({
    ...formApi,
    ...options,
    isUpdate,
    presetPanelOpen,
  }) as unknown as ModelDrawerContext,
);

const title = computed(() =>
  isUpdate.value ? t('pages.common.edit') : t('pages.common.add'),
);

function customFormValueGetter() {
  return JSON.stringify(formApi.form);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

function applyIncomingPreset(presetKey?: string, presetType?: AiModelType) {
  const preset = options.presets.value.find((item) => item.key === presetKey);
  const model =
    presetModelsOfType(preset, presetType ?? 'Chat')[0] ?? preset?.models[0];
  if (!preset || !model) {
    return;
  }
  // 先切用途再套用，避免旧类型字段残留被后端拒绝
  Object.assign(
    formApi.form,
    normalizeAiModelFormValues(
      { ...formApi.form, modelType: model.modelType },
      model.modelType,
    ),
  );
  formApi.applyPreset(preset, model, true);
}

const [BasicDrawer, drawerApi] = useVbenDrawer({
  // 模板面板浮在抽屉遮罩之上（2020），抽屉必须显式声明层级：
  // 否则 Vben 抽屉会退化为 DOM 顺序，遮罩可能盖住浮层；2000 也让面板内的 Select 下拉（2050）在面板之上。
  zIndex: 2000,
  onBeforeClose,
  onClosed: () => handleClosed(),
  onConfirm: () => handleConfirm(),
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);

    try {
      const {
        id,
        presetKey: incomingPreset,
        presetType: incomingType,
      } = drawerApi.getData() as {
        id?: ID;
        presetKey?: string;
        presetType?: AiModelType;
      };
      isUpdate.value = !!id;
      // 面板每次打开都从关闭开始：用户需要时再主动呼出，避免误覆盖
      presetPanelOpen.value = false;
      formApi.lastAuto.value = {
        displayName: '',
        modelKey: '',
        modelName: '',
      };
      // 目录与详情/候选并行：目录失败不阻断编辑已有模型（仅面板不可用）
      const presetReady = options.loadPresets();

      if (isUpdate.value && id) {
        const detail = await aiModelInfo(id);
        Object.assign(
          formApi.form,
          normalizeAiModelFormValues(
            {
              ...createAiModelFormValues(),
              ...detail,
              // 编辑时密钥留空 = 不修改（后端显式支持，避免误清空）
              apiKey: '',
              dailyCallLimit: detail.dailyCallLimit ?? 0,
              dailyTokenLimit: detail.dailyTokenLimit ?? 0,
              fallbackChain: normalizeFallbackChain(detail.fallbackChain),
              modelType: detail.modelType ?? 'Chat',
              remark: detail.remark ?? '',
            },
            detail.modelType ?? 'Chat',
          ),
        );
      } else {
        Object.assign(formApi.form, createAiModelFormValues());
      }

      // 必须等目录就绪再做自动套用判断：否则空态引导传入的 presetKey 会扑空，
      // 表现为「只有第二次打开抽屉才生效」
      await presetReady;
      if (!isUpdate.value) {
        // 空态引导传入 presetKey + presetType：套用该用途的第一个模板（用户只需补密钥）
        applyIncomingPreset(incomingPreset, incomingType);
      }
      await formApi.loadFallbackOptions(formApi.form.modelKey);
      await markInitialized();
    } catch (error) {
      // 详情加载失败必须退出 loading 并关闭，否则抽屉会永久转圈
      console.error(error);
      window.message.error(t('pages.ai.model.loadFailed'));
      drawerApi.close();
    } finally {
      drawerApi.drawerLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    try {
      await formInstance.value?.validate();
    } catch {
      // antd 校验不通过会 reject：字段下方已标红，这里补一条整体提示，
      // 否则用户看到的是「点了保存没反应」，会误以为已保存
      window.message.warning(t('pages.ai.model.formValidateFailed'));
      return;
    }
    if (formApi.needsApiKeyConfirm.value) {
      const proceed = await formApi.confirmMissingApiKey();
      if (!proceed) {
        return;
      }
    }
    const data = normalizeAiModelFormValues(
      cloneDeep(formApi.form),
      formApi.form.modelType,
    );
    await (isUpdate.value ? aiModelUpdate(data) : aiModelAdd(data));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch (error) {
    // 业务码与网络异常由请求层统一提示，这里兜底未预期异常
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  presetPanelOpen.value = false;
  Object.assign(formApi.form, createAiModelFormValues());
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="680">
    <template #extra>
      <a-button
        size="small"
        :type="presetPanelOpen ? 'primary' : 'default'"
        @click="presetPanelOpen = !presetPanelOpen"
      >
        <IconifyIcon class="mr-1 size-3.5" icon="lucide:sparkles" />
        {{ $t('pages.ai.model.presetEntry') }}
      </a-button>
    </template>

    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formApi.form">
      <ModelConnectionSection />
      <ModelRuntimeSection />
      <ModelGovernanceSection />
    </Form>

    <!-- 测试连接与「确定」同排：测试失败不阻断保存（隔离网络下仍需先落库） -->
    <template #center-footer>
      <a-button
        :disabled="formApi.testDisabled.value"
        :icon="h(ThunderboltOutlined)"
        :loading="formApi.testing.value"
        @click="formApi.handleTest"
      >
        {{ $t('pages.ai.model.testConnection') }}
      </a-button>
    </template>

    <AiModelPresetPanel
      v-model:open="presetPanelOpen"
      :has-existing="options.hasExistingPresetValues.value"
      :load-failed="options.presetsLoadFailed.value"
      :loading="options.presetsLoading.value"
      :model-type="formApi.form.modelType"
      :presets="options.presets.value"
      @apply="formApi.handlePanelApply"
      @retry="options.loadPresets"
    />
  </BasicDrawer>
</template>
