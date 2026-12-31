<script setup lang="ts">
import { cn } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';

interface Props {
  /** 卡片描述，未提供时展示占位文案 */
  description?: string;
  /** 禁用态（如应用无可用菜单） */
  disabled?: boolean;
  /** 卡片标题 */
  title?: string;
}

defineOptions({ name: 'AppCard' });

withDefaults(defineProps<Props>(), {
  description: '',
  disabled: false,
  title: '',
});

const { t } = useMudI18n();

</script>

<template>
  <article
    :class="
      cn(
        'border-border bg-card flex flex-col rounded-xl border p-5',
        disabled && 'opacity-60',
      )
    "
  >
    <h3 class="text-foreground m-0 text-base font-semibold">{{ title }}</h3>
    <p class="text-muted-foreground min-h-10 text-sm">
      {{ description || t('ui.appCard.emptyDescription') }}
    </p>
    <div v-if="$slots.action" class="mt-auto">
      <slot name="action"></slot>
    </div>
  </article>
</template>
