<!--
  图标选择器（公共组件）：
  - 候选来自 icon-catalog.ts 的分组清单（含系统内置菜单图标），全部走离线 Iconify，内网可用；
  - 值为 Iconify 名称（如 mdi:file-word-outline）；空串与后端历史默认值 "#" 均视为未设置；
  - 候选外的历史值（如 svg:qq）在面板顶部单列为「当前值」，避免看不出已选中；
  - 面板支持按名称搜索，再次点击已选图标可取消选择。
-->
<script setup lang="ts">
import { computed, ref } from 'vue';

import { IconifyIcon, X } from '@mud/ui/icons';
import { useMudI18n } from '@mud/ui/locales';
import { Input, Popover } from 'antdv-next';

import { ICON_PICKER_GROUPS, ICON_PICKER_ICON_SET } from './icon-catalog';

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
    placeholder: '',
  },
);

const emit = defineEmits<{ 'update:modelValue': [value: string] }>();

const { t } = useMudI18n();

const open = ref(false);
const keyword = ref('');

/** 后端历史约定：菜单图标默认值为 "#"，与空值同义；本地 SVG 等非 Iconify 值按原样保留 */
function isBlankIcon(value?: null | string) {
  const text = (value ?? '').trim();
  return !text || text === '#';
}

const currentIcon = computed(() => {
  const text = (props.modelValue ?? '').trim();
  return isBlankIcon(text) ? '' : text;
});

/** 历史自定义图标不在候选清单内（如 svg:xxx），面板顶部单列一项，避免看起来"没选中" */
const extraIcon = computed(() =>
  currentIcon.value && !ICON_PICKER_ICON_SET.has(currentIcon.value)
    ? currentIcon.value
    : '',
);

const showExtraIcon = computed(
  () => Boolean(extraIcon.value) && !keyword.value.trim(),
);

const localizedGroups = computed(() =>
  ICON_PICKER_GROUPS.map((group) => ({
    ...group,
    label: t(group.labelKey),
  })),
);

const groups = computed(() => {
  const search = keyword.value.trim().toLowerCase();
  if (!search) {
    return localizedGroups.value;
  }
  return localizedGroups.value
    .map((group) => ({
      ...group,
      icons: group.icons.filter((icon) => icon.toLowerCase().includes(search)),
    }))
    .filter((group) => group.icons.length > 0);
});

const total = computed(() =>
  groups.value.reduce((sum, group) => sum + group.icons.length, 0),
);

function handleSelect(icon: string) {
  emit('update:modelValue', icon === currentIcon.value ? '' : icon);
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
          :placeholder="t('ui.iconPicker.search')"
          size="small"
        />
        <div class="mt-2 max-h-[264px] overflow-y-auto pr-1">
          <div
            v-if="showExtraIcon"
            class="mb-2"
            data-test="icon-picker-current"
          >
            <div class="text-muted-foreground mb-1 text-xs">
              {{ t('ui.iconPicker.current') }}
            </div>
            <div class="grid grid-cols-8 gap-1">
              <button
                type="button"
                :title="extraIcon"
                class="bg-primary/10 text-primary flex h-8 items-center justify-center rounded-md"
                @click="handleSelect(extraIcon)"
              >
                <IconifyIcon class="size-4" :icon="extraIcon" />
              </button>
            </div>
          </div>
          <div v-for="group in groups" :key="group.labelKey" class="mb-2">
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
                :class="
                  icon === currentIcon ? 'bg-primary/10 text-primary' : ''
                "
                @click="handleSelect(icon)"
              >
                <IconifyIcon class="size-4" :icon="icon" />
              </button>
            </div>
          </div>
          <div
            v-if="total === 0 && !showExtraIcon"
            class="text-muted-foreground py-6 text-center text-xs"
          >
            {{ t('ui.iconPicker.empty') }}
          </div>
        </div>
      </div>
    </template>
    <Input
      class="w-full cursor-pointer"
      :disabled="disabled"
      :placeholder="placeholder || t('ui.iconPicker.placeholder')"
      readonly
      :value="currentIcon"
    >
      <template #prefix>
        <IconifyIcon v-if="currentIcon" class="size-4" :icon="currentIcon" />
      </template>
      <template v-if="allowClear && currentIcon" #suffix>
        <X
          class="text-muted-foreground hover:text-foreground size-3.5"
          @click.stop="handleClear"
        />
      </template>
    </Input>
  </Popover>
</template>
