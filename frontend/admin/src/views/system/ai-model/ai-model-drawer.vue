<script setup lang="ts">
import type { AiModel } from '@/api/system/ai-model/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  aiModelAdd,
  aiModelInfo,
  aiModelPage,
  aiModelUpdate,
} from '@/api/system/ai-model';
import { useVbenDrawer } from '@/components';
import { FormInput, FormTextArea as TextArea } from '@/components/global/form';
import { DictEnum, FORM_LABEL_COL } from '@/constants';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import {
  Divider,
  Form,
  FormItem,
  InputNumber,
  RadioGroup,
  Select,
} from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add'),
);

type FormData = Partial<AiModel>;

function getDefaultValues(): FormData {
  return {
    apiKey: '',
    baseUrl: '',
    dailyQuota: 0,
    displayName: '',
    fallbackModelKey: null,
    id: undefined,
    isDefault: 'N',
    maxContextMessages: 0,
    modelKey: '',
    modelName: '',
    provider: '',
    remark: '',
    status: '0',
    supportsTools: 'Y',
    systemPrompt: '',
    timeoutSeconds: 60,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 字典选项在 script 内取好，模板里只做绑定（避免模板内多次调用字典工具） */
const yesNoOptions = getDictOptions(DictEnum.SYS_YES_NO);
const statusOptions = getDictOptions(DictEnum.SYS_NORMAL_DISABLE);

/** 降级模型候选：其它「已启用」模型（后端也会校验存在且启用，这里只做防呆） */
const fallbackOptions = ref<{ label: string; value: string }[]>([]);

async function loadFallbackOptions(selfKey?: string) {
  try {
    const page = await aiModelPage({ pageNum: 1, pageSize: 200 });
    fallbackOptions.value = (page?.rows ?? [])
      .filter(
        (item) =>
          item.status === '0' &&
          item.modelKey !== selfKey &&
          item.modelKey !== formData.value.modelKey,
      )
      .map((item) => ({
        label: `${item.displayName}（${item.modelKey}）`,
        value: item.modelKey,
      }));
  } catch {
    // 候选拉取失败不阻断表单：手填由后端校验兜底
    fallbackOptions.value = [];
  }
}

const formRules = ref<AntdFormRules<FormData>>({
  baseUrl: [
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^https?:\/\/\S+/.test(value)) {
          return;
        }
        throw new Error(
          '请输入 http(s) 开头的绝对地址，如 https://api.deepseek.com/v1',
        );
      },
    },
  ],
  modelKey: [
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^[a-z0-9][a-z0-9_-]*$/.test(value)) {
          return;
        }
        throw new Error('只允许小写字母、数字、连字符与下划线');
      },
    },
  ],
  modelName: [{ required: true, message: $t('ui.formRules.required') }],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);

    const { id } = drawerApi.getData() as { id?: number | string };
    isUpdate.value = !!id;
    if (isUpdate.value && id) {
      const detail = await aiModelInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...detail,
        // 编辑时密钥留空 = 不修改（后端显式支持，避免误清空）
        apiKey: '',
        dailyQuota: detail.dailyQuota ?? 0,
        fallbackModelKey: detail.fallbackModelKey ?? null,
        systemPrompt: detail.systemPrompt ?? '',
        remark: detail.remark ?? '',
      };
    } else {
      formData.value = getDefaultValues();
    }
    await loadFallbackOptions(formData.value.modelKey);
    await markInitialized();

    drawerApi.drawerLoading(false);
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? aiModelUpdate(data) : aiModelAdd(data));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="680">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <Divider>基本信息</Divider>
      <FormItem label="模型标识" name="modelKey" :rules="formRules.modelKey">
        <FormInput
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          placeholder="小写字母/数字/-/_，如 deepseek-chat"
        />
      </FormItem>
      <FormItem label="展示名" name="displayName">
        <FormInput
          v-model:value="formData.displayName"
          allow-clear
          class="w-full"
          placeholder="留空则使用上游模型名"
        />
      </FormItem>
      <FormItem label="供应商" name="provider">
        <FormInput
          v-model:value="formData.provider"
          allow-clear
          class="w-full"
          placeholder="openai / deepseek / qwen / ollama（仅展示与统计）"
        />
      </FormItem>
      <FormItem label="端点" name="baseUrl" :rules="formRules.baseUrl">
        <FormInput
          v-model:value="formData.baseUrl"
          allow-clear
          class="w-full"
          placeholder="https://api.deepseek.com/v1"
        />
      </FormItem>
      <FormItem
        label="上游模型名"
        name="modelName"
        :rules="formRules.modelName"
      >
        <FormInput
          v-model:value="formData.modelName"
          allow-clear
          class="w-full"
          placeholder="deepseek-chat"
        />
      </FormItem>
      <FormItem label="密钥" name="apiKey">
        <FormInput
          v-model:value="formData.apiKey"
          allow-clear
          class="w-full"
          :placeholder="
            isUpdate
              ? `留空表示不修改${formData.apiKeyMasked ? `（当前 ${formData.apiKeyMasked}）` : ''}`
              : 'sk-...（Ollama 等本地模型可留空）'
          "
        />
      </FormItem>

      <Divider>运行参数</Divider>
      <FormItem label="超时（秒）" name="timeoutSeconds">
        <InputNumber
          v-model:value="formData.timeoutSeconds"
          class="w-full"
          :max="600"
          :min="5"
        />
      </FormItem>
      <FormItem label="上下文条数" name="maxContextMessages">
        <InputNumber
          v-model:value="formData.maxContextMessages"
          class="w-full"
          :max="200"
          :min="0"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        上下文条数 0 表示继承全局 Ai:MaxMessages；非 0 时只能更小
      </div>
      <FormItem label="模型指令" name="systemPrompt">
        <TextArea
          v-model:value="formData.systemPrompt"
          allow-clear
          class="w-full"
          :rows="3"
          placeholder="留空则继承全局 Ai:SystemPrompt"
        />
      </FormItem>
      <FormItem label="工具调用" name="supportsTools">
        <RadioGroup
          v-model:value="formData.supportsTools"
          button-style="solid"
          :options="yesNoOptions"
          option-type="button"
        />
      </FormItem>

      <Divider>治理策略</Divider>
      <FormItem label="每日配额" name="dailyQuota">
        <InputNumber
          v-model:value="formData.dailyQuota"
          class="w-full"
          :max="100000"
          :min="0"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        每用户每天调用上限，0 表示不限；超限直接拒绝（不会降级到其它模型）
      </div>
      <FormItem label="降级模型" name="fallbackModelKey">
        <Select
          v-model:value="formData.fallbackModelKey"
          allow-clear
          class="w-full"
          :options="fallbackOptions"
          placeholder="不降级（主模型不可用时直接报错）"
          show-search
          option-filter-prop="label"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        仅当主模型在"首字节前"失败（连接/超时/上游错误）时单层降级；已产生内容不切换模型
      </div>

      <Divider>状态</Divider>
      <!-- 启停只有 changeStatus 一条写路径（停用默认模型必须被拒绝），编辑态不再暴露，
           避免"改了抽屉里的状态但不生效"这种静默失效 -->
      <FormItem v-if="!isUpdate" label="状态" name="status">
        <RadioGroup
          v-model:value="formData.status"
          button-style="solid"
          :options="statusOptions"
          option-type="button"
        />
      </FormItem>
      <div
        v-else
        class="text-muted-foreground mb-4 pl-[110px] text-xs leading-5"
      >
        启用/停用请在列表中切换（默认模型不可停用）
      </div>
      <FormItem label="是否默认" name="isDefault">
        <RadioGroup
          v-model:value="formData.isDefault"
          button-style="solid"
          :options="yesNoOptions"
          option-type="button"
        />
      </FormItem>
      <FormItem label="备注" name="remark">
        <TextArea
          v-model:value="formData.remark"
          :rows="4"
          allow-clear
          class="w-full"
        />
      </FormItem>
    </Form>
  </BasicDrawer>
</template>
