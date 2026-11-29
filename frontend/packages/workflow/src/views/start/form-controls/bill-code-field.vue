<!--
  单据编号控件（运行期）：只读展示，值由服务端在发起/办理时生成并写入 formData。
  不请求编号接口、不允许编辑；提交后再次打开显示已生成的编号。
-->
<script setup lang="ts">
import { Input } from 'antdv-next';

withDefaults(
  defineProps<{
    /** 是否禁用（整表只读时由表单引擎注入） */
    disabled?: boolean;
    /** 当前值（提交后由服务端回填） */
    modelValue?: null | string;
    /** 占位提示 */
    placeholder?: string;
    /** 编码规则编码（仅用于提示/排查，前端不据此取号） */
    ruleCode?: string;
  }>(),
  {
    disabled: true,
    modelValue: undefined,
    placeholder: '提交后自动生成',
    ruleCode: '',
  },
);
</script>

<template>
  <Input
    :value="modelValue ?? ''"
    :disabled="disabled || !modelValue"
    :placeholder="modelValue ? undefined : placeholder"
    :title="ruleCode ? `编码规则：${ruleCode}` : undefined"
    readonly
  />
</template>
