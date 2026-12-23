<!--
  表单底部通用操作栏：右对齐按钮容器，供页面 footer 或表单卡片内部复用，
  保证各提交表单页的「取消 / 保存草稿 / 发起」位置与间距一致。
-->
<template>
  <div class="flex w-full flex-wrap items-center justify-end gap-2">
    <slot />
  </div>
</template>
