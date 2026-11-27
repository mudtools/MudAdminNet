import { defineComponent, h } from 'vue';

import { Button } from 'antdv-next';
import { omit } from 'lodash-es';

/**
 * 表格操作列按钮专用。
 *
 * 现实现未声明任何 props，全部走 attrs（`omit({}, [...])` 是历史写法）；
 * 迁移时保留该行为，避免改变既有调用方的绑定方式。
 */
export const ActionButton = defineComponent({
  name: 'ActionButton',
  props: omit({}, ['type', 'ghost', 'size']),
  setup(props, { attrs, slots }) {
    return () =>
      h(
        Button,
        {
          ...props,
          ...attrs,
          type: 'link',
          size: 'small',
        },
        slots,
      );
  },
});
