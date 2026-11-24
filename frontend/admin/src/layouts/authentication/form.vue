<script setup lang="ts">
defineOptions({
  name: 'AuthenticationFormView',
});

const props = defineProps<{
  dataSide?: 'bottom' | 'left' | 'right' | 'top';
}>();
</script>

<template>
  <div
    class="flex-col-center bg-background dark:bg-background-deep relative overflow-hidden px-6 py-10 lg:flex-initial lg:px-10"
    :class="props.dataSide === 'left' ? 'lg:border-border/70 lg:border-r' : ''"
  >
    <!-- 顶部柔光，弱化纯色背景的空旷感 -->
    <div class="auth-form-glow pointer-events-none absolute inset-0"></div>

    <div class="relative z-[1] flex w-full flex-col items-center">
      <slot></slot>
      <!-- Router View with Transition and KeepAlive -->
      <RouterView v-slot="{ Component, route }">
        <Transition appear mode="out-in" name="slide-right">
          <KeepAlive :include="['Login']">
            <component
              :is="Component"
              :key="route.fullPath"
              class="side-content mt-6 w-full sm:mx-auto md:max-w-md lg:max-w-[400px]"
              :data-side="props.dataSide"
            />
          </KeepAlive>
        </Transition>
      </RouterView>
    </div>
  </div>
</template>

<style scoped>
.auth-form-glow {
  background: radial-gradient(
    60% 38% at 50% 0%,
    var(--ant-color-primary-bg) 0%,
    transparent 70%
  );
  opacity: 0.7;
}
</style>
