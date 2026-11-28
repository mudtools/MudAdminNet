<script setup lang="ts">
import type { ToolbarType } from './types';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';

import AuthenticationFormView from './form.vue';
import PelicanBike from './icons/pelican-bike.vue';
import Toolbar from './toolbar.vue';

interface Props {
  appName?: string;
  logo?: string;
  logoDark?: string;
  pageTitle?: string;
  pageDescription?: string;
  sloganImage?: string;
  toolbar?: boolean;
  toolbarList?: ToolbarType[];
  clickLogo?: () => void;
}

const props = withDefaults(defineProps<Props>(), {
  appName: '',
  logo: '',
  logoDark: '',
  pageDescription: '',
  pageTitle: '',
  sloganImage: '',
  toolbar: true,
  toolbarList: () => ['language', 'layout', 'theme'],
  clickLogo: () => {},
});

const { authPanelCenter, authPanelLeft, authPanelRight, isDark } =
  usePreferences();

/**
 * @zh_CN 根据主题选择合适的 logo 图标
 */
const logoSrc = computed(() => {
  // 如果是暗色主题且提供了 logoDark，则使用暗色主题的 logo
  if (isDark.value && props.logoDark) {
    return props.logoDark;
  }
  // 否则使用默认的 logo
  return props.logo;
});

/**
 * @zh_CN 品牌面板底部的技术栈标签（专有名词，不做翻译）
 */
const techTags = [
  '.NET 10',
  'MAF',
  'CQRS(Mediator)',
  'Quartz.NET',
  'Vue 3',
  'Ant Design',
  'Vxe-Table',
  'Tailwind CSS',
];
</script>

<template>
  <div
    :class="[isDark ? 'dark' : '']"
    class="flex min-h-full flex-1 overflow-x-hidden select-none"
  >
    <template v-if="toolbar">
      <slot name="toolbar">
        <Toolbar :toolbar-list="toolbarList" />
      </slot>
    </template>
    <!-- 左侧认证面板 -->
    <AuthenticationFormView
      v-if="authPanelLeft"
      class="min-h-full w-2/5 flex-1"
      data-side="left"
    />

    <slot name="logo">
      <!-- 头部 Logo 和应用名称 -->
      <div
        v-if="logoSrc || appName"
        class="absolute top-0 left-0 z-10 flex flex-1"
        @click="clickLogo"
      >
        <div
          class="text-foreground lg:text-foreground mt-4 ml-4 flex flex-1 items-center sm:top-6 sm:left-6"
        >
          <img
            v-if="logoSrc"
            :key="logoSrc"
            :alt="appName"
            :src="logoSrc"
            class="mr-2"
            width="42"
          />
          <p v-if="appName" class="m-0 text-xl font-medium">
            {{ appName }}
          </p>
        </div>
      </div>
    </slot>

    <!-- 品牌介绍面板 -->
    <div v-if="!authPanelCenter" class="relative hidden w-0 flex-1 lg:block">
      <div
        class="auth-stage bg-background-deep absolute inset-0 size-full overflow-hidden dark:bg-[#070709]"
      >
        <!-- 背景装饰：点阵网格 + 双色柔光 -->
        <div class="auth-grid absolute inset-0"></div>
        <div class="auth-glow auth-glow--primary"></div>
        <div class="auth-glow auth-glow--secondary"></div>

        <div
          :key="authPanelLeft ? 'left' : authPanelRight ? 'right' : 'center'"
          class="relative z-[1] flex h-full flex-col items-center justify-center px-10"
          :class="{
            'enter-x': authPanelLeft,
            '-enter-x': authPanelRight,
          }"
        >
          <template v-if="sloganImage">
            <img
              :alt="appName"
              :src="sloganImage"
              class="animate-float h-64 w-2/5"
            />
          </template>
          <slot v-else name="illustration">
            <PelicanBike :alt="appName" />
          </slot>

          <h1
            class="text-foreground mt-6 max-w-[15em] text-center text-3xl font-semibold tracking-tight lg:text-[32px] lg:leading-[1.3]"
          >
            {{ pageTitle }}
          </h1>
          <p
            class="text-muted-foreground mt-4 max-w-sm text-center text-sm leading-relaxed"
          >
            {{ pageDescription }}
          </p>

          <div class="auth-divider mt-8"></div>

          <ul class="mt-6 flex flex-wrap items-center justify-center gap-2">
            <li v-for="tag in techTags" :key="tag" class="auth-tag">
              {{ tag }}
            </li>
          </ul>
        </div>
      </div>
    </div>

    <!-- 中心认证面板 -->
    <div v-if="authPanelCenter" class="flex-center relative w-full">
      <div class="login-background absolute top-0 left-0 size-full"></div>
      <AuthenticationFormView
        class="shadow-float shadow-primary/5 md:bg-background w-full rounded-3xl pb-20 md:w-2/3 lg:w-1/2 xl:w-[36%]"
        data-side="bottom"
      />
    </div>

    <!-- 右侧认证面板 -->
    <AuthenticationFormView
      v-if="authPanelRight"
      class="min-h-full w-2/5 flex-1"
      data-side="right"
    />
  </div>
</template>

<style scoped>
.login-background {
  background: linear-gradient(
    154deg,
    #07070915 30%,
    color-mix(in srgb, var(--ant-color-primary) 30%, transparent) 48%,
    #07070915 64%
  );
  filter: blur(100px);
}

.dark .login-background {
  background: linear-gradient(
    154deg,
    #07070915 30%,
    color-mix(in srgb, var(--ant-color-primary) 20%, transparent) 48%,
    #07070915 64%
  );
  filter: blur(100px);
}

/* 品牌面板与表单面板之间的渐变分隔线 */
.auth-stage::after {
  position: absolute;
  top: 0;
  right: 0;
  bottom: 0;
  width: 1px;
  content: '';
  background: linear-gradient(
    180deg,
    transparent,
    hsl(var(--border) / 70%) 18%,
    hsl(var(--border) / 70%) 82%,
    transparent
  );
}

/* 点阵网格：向四周渐隐，避免出现生硬边界 */
.auth-grid {
  background-image: radial-gradient(
    circle at 1px 1px,
    hsl(var(--foreground) / 14%) 1px,
    transparent 0
  );
  background-size: 22px 22px;
  mask-image: radial-gradient(
    ellipse 72% 58% at 50% 42%,
    #000 6%,
    transparent 76%
  );
}

/* 双色柔光：主色 + 暖色，缓慢漂移制造呼吸感 */
.auth-glow {
  position: absolute;
  border-radius: 50%;
  filter: blur(80px);
  animation: auth-glow-drift 20s ease-in-out infinite;
}

.auth-glow--primary {
  top: -16%;
  right: -12%;
  width: 66%;
  aspect-ratio: 1;
  background: radial-gradient(
    circle,
    color-mix(in srgb, var(--ant-color-primary) 18%, transparent) 0%,
    transparent 68%
  );
}

.auth-glow--secondary {
  bottom: -18%;
  left: -14%;
  width: 58%;
  aspect-ratio: 1;
  background: radial-gradient(
    circle,
    color-mix(in srgb, var(--ant-color-warning) 14%, transparent) 0%,
    transparent 72%
  );
  animation-delay: -9s;
}

.auth-divider {
  width: 48px;
  height: 2px;
  background: linear-gradient(
    90deg,
    transparent,
    var(--ant-color-primary),
    transparent
  );
  border-radius: 9999px;
}

.auth-tag {
  padding: 4px 12px;
  font-size: 12px;
  line-height: 20px;
  color: var(--ant-color-text-secondary);
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: 9999px;
}

@media (prefers-reduced-motion: reduce) {
  .auth-glow {
    animation: none;
  }
}

@keyframes auth-glow-drift {
  0%,
  100% {
    transform: translate3d(0, 0, 0) scale(1);
  }

  50% {
    transform: translate3d(2%, 3%, 0) scale(1.06);
  }
}
</style>
