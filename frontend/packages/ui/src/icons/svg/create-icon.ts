import { defineComponent, h } from 'vue';

import { Icon } from '@iconify/vue/offline';

export function createIconifyIcon(icon: string) {
  return defineComponent({
    name: `Icon-${icon}`,
    setup(props, { attrs }) {
      return () => h(Icon, { icon, ...props, ...attrs });
    },
  });
}
