<!--
  图标选择器（公共组件）：
  - 候选来自 icon-catalog.ts 的分组清单，全部走离线 Iconify，内网可用；
  - 值为 Iconify 名称（如 mdi:file-word-outline），空串表示未设置；
  - 面板支持按名称搜索，再次点击已选图标可取消选择。
-->
<script setup lang="ts">
import { computed, ref } from 'vue';

import { IconifyIcon, X } from '@mud/ui/icons';
import { Input, Popover } from 'antdv-next';

import { ICON_PICKER_GROUPS } from './icon-catalog';

defineOptions({ name: 'IconPicker' });

const props = withDefaults(
  defineProps<{
    allowClear?: boolean;
    disabled?: boolean;
    /** Iconify 名称；null 与空串等价（未设置） */
    modelValue?: null | string;
    placeholder?: string;
  }>(),
  {
    allowClear: true,
    disabled: false,
    modelValue: '',
    placeholder: '选择图标',
  },
);

const emit = defineEmits<{ 'update:modelValue': [value: string] }>();

const open = ref(false);
const keyword = ref('');

const groups = computed(() => {
  const search = keyword.value.trim().toLowerCase();
  if (!search) {
    return ICON_PICKER_GROUPS;
  }
  return ICON_PICKER_GROUPS.map((group) => ({
    ...group,
    icons: group.icons.filter((icon) => icon.toLowerCase().includes(search)),
  })).filter((group) => group.icons.length > 0);
});

const total = computed(() =>
  groups.value.reduce((sum, group) => sum + group.icons.length, 0),
);

function handleSelect(icon: string) {
  emit('update:modelValue', icon === props.modelValue ? '' : icon);
  keyword.value = '';
  open.value = false;
}

function handleClear() {
  emit('update:modelValue', '');
}

function handleOpenChange(next: boolean) {
  open.value = next;
  if (!next) {
    keyword.value = '';
  }
}
</script>

<template>
  <Popover
    :disabled="disabled"
    :open="open"
    placement="bottomLeft"
    trigger="click"
    @update:open="handleOpenChange"
  >
    <template #content>
      <div class="w-[336px]">
        <Input
          v-model:value="keyword"
          allow-clear
          placeholder="搜索图标…"
          size="small"
        />
        <div class="mt-2 max-h-[264px] overflow-y-auto pr-1">
          <div v-for="group in groups" :key="group.label" class="mb-2">
            <div class="text-muted-foreground mb-1 text-xs">
              {{ group.label }}
            </div>
            <div class="grid grid-cols-8 gap-1">
              <button
                v-for="icon in group.icons"
                :key="icon"
                type="button"
                :title="icon"
                class="hover:bg-accent flex h-8 items-center justify-center rounded-md"
                :class="icon === modelValue ? 'bg-primary/10 text-primary' : ''"
                @click="handleSelect(icon)"
              >
                <IconifyIcon class="size-4" :icon="icon" />
              </button>
            </div>
          </div>
          <div
            v-if="total === 0"
            class="text-muted-foreground py-6 text-center text-xs"
          >
            没有匹配的图标
          </div>
        </div>
      </div>
    </template>
    <Input
      class="w-full cursor-pointer"
      :disabled="disabled"
      :placeholder="placeholder"
      readonly
      :value="modelValue ?? ''"
    >
      <template #prefix>
        <IconifyIcon v-if="modelValue" class="size-4" :icon="modelValue" />
      </template>
      <template v-if="allowClear && modelValue" #suffix>
        <X
          class="text-muted-foreground hover:text-foreground size-3.5"
          @click.stop="handleClear"
        />
      </template>
    </Input>
  </Popover>
</template>
