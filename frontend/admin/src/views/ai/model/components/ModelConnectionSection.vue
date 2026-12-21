<script setup lang="ts">
import { AiModelTypeIcon, AiModelTypeLabel } from '@/components';
import {
  FormAutoComplete,
  FormInput,
  FormInputPassword,
} from '@/components/global/form';
import { IconifyIcon } from '@mud/ui/icons';
import { Divider, FormItem, Select } from 'antdv-next';

import { useModelDrawerContext } from '../composables/model-drawer-context';

// 仅渲染连接区字段：通过抽屉上下文读写表单，不重复派生选项或规则
const ctx = useModelDrawerContext();
</script>

<template>
  <div class="contents">
    <Divider>{{ $t('pages.ai.model.sectionBasic') }}</Divider>
    <FormItem
      :label="$t('pages.ai.model.modelKeyLabel')"
      name="modelKey"
      :rules="ctx.formRules.modelKey"
    >
      <FormInput
        v-model:value="ctx.form.modelKey"
        allow-clear
        class="w-full"
        :maxlength="50"
        :placeholder="$t('pages.ai.model.modelKeyPlaceholder')"
      />
    </FormItem>
    <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
      {{ $t('pages.ai.model.modelKeyHint') }}
    </div>
    <div class="grid grid-cols-2 gap-x-4">
      <FormItem
        :label="$t('pages.ai.model.displayNameLabel')"
        name="displayName"
        :rules="ctx.formRules.displayName"
      >
        <FormInput
          v-model:value="ctx.form.displayName"
          allow-clear
          class="w-full"
          :maxlength="100"
          :placeholder="$t('pages.ai.model.displayNamePlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.ai.model.typeLabel')"
        name="modelType"
        :rules="[{ required: true, message: $t('ui.formRules.required') }]"
      >
        <Select
          :value="ctx.form.modelType"
          :options="ctx.modelTypeOptions"
          class="w-full"
          @change="ctx.handleModelTypeSelect"
        >
          <template #prefix>
            <AiModelTypeIcon :type="ctx.form.modelType" />
          </template>
          <template #optionRender="{ option }">
            <AiModelTypeLabel :type="ctx.resolveModelType(option.value)" />
          </template>
        </Select>
      </FormItem>
    </div>
    <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
      {{ ctx.modelTypeHint }}
    </div>

    <FormItem
      :label="$t('pages.ai.model.providerLabel')"
      name="provider"
      :rules="ctx.formRules.provider"
    >
      <!-- 手输的自建网关没有预设，输入框内不显示图标 -->
      <FormAutoComplete
        v-model:value="ctx.form.provider"
        allow-clear
        class="w-full"
        :maxlength="50"
        :options="ctx.providerOptions"
        :placeholder="$t('pages.ai.model.providerPlaceholder')"
      >
        <template #prefix>
          <IconifyIcon
            v-if="ctx.providerPreset"
            :icon="ctx.presetIcon(ctx.form.provider)"
            class="size-4"
          />
        </template>
        <template #optionRender="{ option }">
          <div class="flex items-center gap-2">
            <IconifyIcon
              class="size-4 shrink-0"
              :icon="ctx.presetIcon(option.value)"
            />
            <span class="truncate">{{ option.label ?? option.value }}</span>
          </div>
        </template>
      </FormAutoComplete>
    </FormItem>
    <FormItem
      :label="$t('pages.ai.model.endpointLabel')"
      name="baseUrl"
      :rules="ctx.formRules.baseUrl"
    >
      <FormInput
        v-model:value="ctx.form.baseUrl"
        allow-clear
        class="w-full"
        :maxlength="255"
        :placeholder="$t('pages.ai.model.endpointPlaceholder')"
      />
    </FormItem>
    <div
      v-if="ctx.endpointHint"
      class="mb-4 pl-[110px] text-xs text-orange-500"
    >
      {{ $t('pages.ai.model.endpointHint') }}
    </div>
    <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
      {{ $t('pages.ai.model.endpointProtocolHint') }}
    </div>
    <div
      v-if="ctx.rerankEndpointHint"
      class="text-muted-foreground mb-4 pl-[110px] text-xs"
    >
      {{ ctx.rerankEndpointHint }}
    </div>
    <FormItem
      :label="$t('pages.ai.model.modelNameLabel')"
      name="modelName"
      :rules="ctx.formRules.modelName"
    >
      <FormInput
        v-model:value="ctx.form.modelName"
        allow-clear
        class="w-full"
        :maxlength="100"
        :placeholder="$t('pages.ai.model.modelNamePlaceholder')"
      />
    </FormItem>
    <!-- 密钥单独一行：占位提示较长（编辑态还带掩码），半列会挤成省略号 -->
    <FormItem :label="$t('pages.ai.model.apiKeyLabel')" name="apiKey">
      <FormInputPassword
        v-model:value="ctx.form.apiKey"
        allow-clear
        autocomplete="new-password"
        class="w-full"
        :placeholder="ctx.apiKeyPlaceholder"
      />
    </FormItem>
  </div>
</template>
