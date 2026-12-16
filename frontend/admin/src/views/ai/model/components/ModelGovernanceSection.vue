<script setup lang="ts">
import { FormTextArea as TextArea } from '@/components/global/form';
import { ModelSelect } from '@/components/model-select';
import { Divider, FormItem, InputNumber, RadioGroup } from 'antdv-next';

import { useModelDrawerContext } from '../composables/model-drawer-context';
import { MAX_FALLBACK_CHAIN } from '../model';

// 仅渲染治理与状态区字段：降级链候选与启停联动由上下文提供，不重复拉取
const ctx = useModelDrawerContext();
</script>

<template>
  <div class="contents">
    <Divider>{{ $t('pages.ai.model.sectionGovernance') }}</Divider>
    <div class="grid grid-cols-2 gap-x-4">
      <template v-if="ctx.isChat">
        <FormItem
          :label="$t('pages.ai.model.dailyCallLimitLabel')"
          name="dailyCallLimit"
        >
          <InputNumber
            v-model:value="ctx.form.dailyCallLimit"
            class="w-full"
            :max="100000"
            :min="0"
            :precision="0"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.model.dailyTokenLimitLabel')"
          name="dailyTokenLimit"
        >
          <InputNumber
            v-model:value="ctx.form.dailyTokenLimit"
            class="w-full"
            :max="100000000"
            :min="0"
            :precision="0"
          />
        </FormItem>
      </template>
      <FormItem
        v-if="ctx.isChat"
        :label="$t('pages.ai.model.fallbackChainLabel')"
        name="fallbackChain"
      >
        <div class="grid grid-cols-3 gap-x-3">
          <ModelSelect
            v-for="slot in MAX_FALLBACK_CHAIN"
            :key="slot"
            allow-clear
            class="w-full"
            :keep-unavailable="false"
            :options="ctx.fallbackSlotOptions[slot - 1]"
            purpose="Chat"
            source="system"
            :placeholder="
              $t('pages.ai.model.fallbackSlotPlaceholder', { slot })
            "
            :value="ctx.fallbackSlots[slot - 1]"
            @change="
              (value: string | undefined) =>
                ctx.setFallbackSlot(slot - 1, value ?? null)
            "
          />
        </div>
      </FormItem>
    </div>
    <div
      v-if="ctx.isChat"
      class="text-muted-foreground mb-4 pl-[110px] text-xs"
    >
      {{ $t('pages.ai.model.dailyLimitHint') }}
    </div>
    <div
      v-if="ctx.isChat"
      class="text-muted-foreground mb-4 pl-[110px] text-xs"
    >
      {{ $t('pages.ai.model.fallbackChainHint') }}
    </div>

    <Divider>{{ $t('pages.ai.model.sectionStatus') }}</Divider>
    <!-- 启停只有 changeStatus 一条写路径（停用默认模型必须被拒绝），编辑态不再暴露，
       避免"改了抽屉里的状态但不生效"这种静默失效 -->
    <div class="grid grid-cols-2 gap-x-4">
      <FormItem
        v-if="!ctx.isUpdate"
        :label="$t('pages.common.status')"
        name="status"
      >
        <RadioGroup
          v-model:value="ctx.form.status"
          button-style="solid"
          :options="ctx.statusOptions"
          option-type="button"
        />
      </FormItem>
      <FormItem
        :class="{ 'col-span-2': ctx.isUpdate }"
        :label="$t('pages.ai.model.isDefaultLabel')"
        name="isDefault"
      >
        <RadioGroup
          v-model:value="ctx.form.isDefault"
          button-style="solid"
          :disabled="ctx.defaultModelDisabled"
          :options="ctx.yesNoOptions"
          option-type="button"
        />
      </FormItem>
    </div>
    <div
      v-if="ctx.isUpdate"
      class="text-muted-foreground mb-4 pl-[110px] text-xs leading-5"
    >
      {{ $t('pages.ai.model.statusLockedHint') }}
    </div>
    <div
      v-if="ctx.defaultModelDisabled"
      class="text-muted-foreground mb-4 pl-[110px] text-xs"
    >
      {{ $t('pages.ai.model.disabledDefaultHint') }}
    </div>
    <FormItem
      :label="$t('pages.ai.model.remarkLabel')"
      name="remark"
      :rules="ctx.formRules.remark"
    >
      <TextArea
        v-model:value="ctx.form.remark"
        allow-clear
        class="w-full"
        :maxlength="500"
        :rows="4"
      />
    </FormItem>
  </div>
</template>
