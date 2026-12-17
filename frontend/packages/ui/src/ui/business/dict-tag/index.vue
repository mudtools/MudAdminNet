<script lang="ts">
import type { DictData } from '@mud/contracts';

import type { PropType } from 'vue';

import type { DictFallback } from './type';

import { computed, defineComponent, h, isVNode } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Spin, Tag } from 'antdv-next';
import { isFunction, isString } from 'lodash-es';

import { tagTypes } from './data';

export default defineComponent({
  name: 'DictTag',
  props: {
    /**
     * 字典项options
     */
    dicts: {
      required: false,
      type: Array as PropType<DictData[]>,
      default: () => [],
    },
    /**
     * 当前值
     */
    value: {
      required: true,
      type: [Number, String],
    },
    /**
     * 未匹配到字典项的fallback
     */
    fallback: {
      required: false,
      type: [String, Function] as PropType<DictFallback>,
      default: 'unknown',
    },
    /**
     * 是否正在取字典。由调用方从 dict store 观察 `isDictLoading` 传入；
     * 为空字典且非加载态时按 fallback 降级显示原值，不再永久 loading
     */
    loading: {
      required: false,
      type: Boolean,
      default: false,
    },
    /**
     * 字典类型：传入后按 `dict.<type>.<value>` 翻译，缺词条回退数据库中文标签
     */
    dictType: {
      required: false,
      type: String,
      default: '',
    },
  },
  setup(props) {
    // 单元测试可能未安装 i18n 插件；取不到时回退数据库标签
    let i18n: null | {
      t: (key: string, fallback: string) => unknown;
    } = null;
    try {
      i18n = useI18n() as unknown as {
        t: (key: string, fallback: string) => unknown;
      };
    } catch {
      i18n = null;
    }
    const color = computed<string>(() => {
      const current = props.dicts.find((item) => item.dictValue == props.value);
      const listClass = current?.listClass ?? '';
      // 是否为默认的颜色
      const isDefault = Reflect.has(tagTypes, listClass);
      // 判断是默认还是自定义颜色
      if (isDefault) {
        // 这里做了antd - element-plus的兼容
        return tagTypes[listClass]!.color;
      }
      return listClass;
    });

    const cssClass = computed<string>(() => {
      const current = props.dicts.find((item) => item.dictValue == props.value);
      return current?.cssClass ?? '';
    });

    /**
     * 返回null 走 fallback逻辑
     */
    const label = computed<null | string>(() => {
      const current = props.dicts.find((item) => item.dictValue == props.value);
      if (!current) {
        return null;
      }
      return props.dictType && i18n
        ? (i18n.t(
            `dict.${props.dictType}.${props.value}`,
            current.dictLabel,
          ) as string)
        : current.dictLabel;
    });

    const showLoading = computed(() => {
      // 只有显式告知“取数中”才显示 loading；空字典/失败一律降级为 fallback
      return props.loading && (props.dicts?.length ?? 0) === 0;
    });

    return {
      color,
      cssClass,
      label,
      showLoading,
    };
  },
  render() {
    const { color, cssClass, label, showLoading, fallback, value, $slots } =
      this;

    // 取数中且尚无选项
    if (showLoading) {
      return h('div', null, [h(Spin, { size: 'small', spinning: true })]);
    }

    /**
     * 没有匹配到字典（label === null）的fallback
     * 可为string/Vnode
     */
    if (label === null) {
      // 优先返回slot
      if ($slots.fallback) {
        return $slots.fallback(value);
      }
      // VNode / String
      if (isFunction(fallback)) {
        const rValue = fallback(value);
        if (isVNode(rValue)) {
          return h(rValue);
        }
        return h('div', null, String(rValue));
      }
      // 默认显示 unknown 文案
      if (isString(fallback)) {
        return h('div', null, fallback);
      }
    }

    // 有color 属性 渲染Tag
    if (color) {
      return h('div', null, [h(Tag, { class: cssClass, color }, () => label)]);
    }

    return h('div', null, [h('div', { class: cssClass }, String(label))]);
  },
});
</script>
