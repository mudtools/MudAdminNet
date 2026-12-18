<script setup lang="ts">
import { h, ref } from 'vue';

import { Page } from '@/components';
import { $t } from '@/locales';
import { MenuUnfoldOutlined } from '@antdv-next/icons';

import DictDataPanel from './data/index.vue';
import DictTypePanel from './type/index.vue';

// 左栏仅作「类型导航」，桌面端可收起把宽度让给右侧数据表；
// 小屏本就上下堆叠，收起态不生效（由 lg: 断点控制）。
const typeCollapsed = ref(false);
</script>

<template>
  <Page
    :auto-content-height="true"
    content-class="flex flex-col lg:flex-row gap-3"
  >
    <!-- 左窄：类型导航，桌面端固定 460px，小屏占满整行 -->
    <DictTypePanel
      class="min-h-0 w-full flex-1 overflow-hidden lg:flex-none lg:shrink-0"
      :class="typeCollapsed ? 'lg:hidden' : 'lg:w-[460px]'"
      @toggle-collapse="typeCollapsed = true"
    />

    <!-- 收起后的窄条：仅桌面端展示，点击展开左栏 -->
    <div
      v-if="typeCollapsed"
      class="border-border bg-card hidden h-full w-10 shrink-0 flex-col items-center gap-2 rounded-lg border py-2 lg:flex"
    >
      <a-button
        :icon="h(MenuUnfoldOutlined)"
        :title="$t('pages.common.expand')"
        size="small"
        type="text"
        @click="typeCollapsed = false"
      />
      <span class="text-muted-foreground text-xs [writing-mode:vertical-rl]">
        {{ $t('pages.system.dict.type.list') }}
      </span>
    </div>

    <!-- 右宽：字典数据表占满剩余宽度 -->
    <DictDataPanel class="min-w-0 flex-1 overflow-hidden" />
  </Page>
</template>
