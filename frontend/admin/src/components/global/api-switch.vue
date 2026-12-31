<script setup lang="ts">
import type { SwitchProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { $t } from '@/locales';
import { isRequestNotifiedError } from '@/utils/http/error';
import { Switch } from 'antdv-next';
import { isFunction } from 'lodash-es';

interface Props {
  /**
   * 选中的文本
   * @default i18n 启用
   */
  checkedText?: string;
  /**
   * 未选中的文本
   * @default i18n 禁用
   */
  unCheckedText?: string;
  disabled?: boolean;
  /**
   * 需要自己在内部处理更新的逻辑 因为status已经双向绑定了 可以直接获取
   */
  api: (checked: SwitchProps['checked']) => PromiseLike<void>;
  /**
   * 更新前是否弹窗确认
   * @default false
   */
  confirm?: boolean;
  /**
   * 对应的提示内容
   * @param checked 选中的值(更新后的值)
   * @default string '确认要更新状态吗？'
   */
  confirmText?: (checked: SwitchProps['checked']) => string;
}

const props = withDefaults(defineProps<Props>(), {
  checkedText: undefined,
  unCheckedText: undefined,
  confirm: false,
  confirmText: undefined,
});

const emit = defineEmits<{ reload: [] }>();

// 修改为computed 支持语言切换
const checkedTextComputed = computed(() => {
  return props.checkedText ?? $t('pages.common.enable');
});

const unCheckedTextComputed = computed(() => {
  return props.unCheckedText ?? $t('pages.common.disable');
});

const currentChecked = defineModel<SwitchProps['checked']>('value', {
  default: false,
});

const loading = ref(false);
/** 确认弹窗是否开启中：避免确认期间再次点击重复触发 */
let confirming = false;

async function submitUpdate(
  checked: SwitchProps['checked'],
  lastStatus: boolean,
) {
  if (loading.value) {
    return;
  }
  loading.value = true;
  try {
    const { api } = props;
    if (isFunction(api)) {
      await api(checked);
    }
    emit('reload');
  } catch (error) {
    console.error(error);
    currentChecked.value = lastStatus;
    if (!isRequestNotifiedError(error)) {
      window.message.error($t('pages.common.updateStatusFailed'));
    }
  } finally {
    loading.value = false;
  }
}

function confirmUpdate(checked: SwitchProps['checked'], lastStatus: boolean) {
  if (confirming) {
    return;
  }
  confirming = true;
  const content = isFunction(props.confirmText)
    ? props.confirmText(checked)
    : $t('pages.common.confirmStatusUpdate');

  window.modal.confirm({
    title: $t('common.prompt'),
    content,
    centered: true,
    onOk: async () => {
      confirming = false;
      await submitUpdate(checked, lastStatus);
    },
    onCancel: () => {
      confirming = false;
      currentChecked.value = lastStatus;
    },
  });
}

function handleChange(checked: boolean, e: Event) {
  // 阻止事件冒泡 否则会跟行选中冲突
  e.stopPropagation();
  if (loading.value || confirming) {
    return;
  }
  // 原本的状态
  const lastStatus = !checked;
  // 切换状态
  currentChecked.value = checked;
  if (props.confirm) {
    confirmUpdate(checked, lastStatus);
    return;
  }
  void submitUpdate(checked, lastStatus);
}
</script>

<template>
  <Switch
    v-bind="$attrs"
    :loading="loading"
    :disabled="disabled"
    :checked="currentChecked"
    :checked-children="checkedTextComputed"
    :un-checked-children="unCheckedTextComputed"
    @change="handleChange"
  />
</template>
