import type { AiToolItem } from '@/api/ai/tool/model';

import { defineComponent, h } from 'vue';

import { vi } from 'vitest';

/** 工具页测试共用的 window 提示与确认桩 */
export const messageSpies = {
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
};

export const windowModalConfirm = vi.fn();

export const antdvModalConfirm = vi.fn();

export function makeTool(
  partial: Partial<AiToolItem> & Pick<AiToolItem, 'name' | 'toolKey'>,
): AiToolItem {
  return {
    categoryCode: 'business',
    description: '',
    displayName: partial.name,
    requiresGrant: true,
    roleGrants: [],
    ...partial,
  };
}

function passthrough(name: string, props: string[] = []) {
  return defineComponent({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
}

/** 工具页相关组件共用的 antdv-next 轻量桩 */
export function createAntdvStubs() {
  const Button = defineComponent({
    name: 'AntButton',
    props: ['block', 'danger', 'disabled', 'icon', 'loading', 'size', 'type'],
    emits: ['click'],
    setup(props: any, { emit, slots }: any) {
      return () =>
        h(
          'button',
          {
            disabled: props.disabled,
            onClick: () => {
              if (!props.disabled) {
                emit('click');
              }
            },
            type: 'button',
          },
          slots.default?.(),
        );
    },
  });
  const Card = defineComponent({
    name: 'AntCard',
    props: ['size', 'styles'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: 'ant-card' }, slots.default?.());
    },
  });
  const Checkbox = defineComponent({
    name: 'AntCheckbox',
    props: ['checked', 'disabled'],
    emits: ['update:checked'],
    setup(props: any, { emit }: any) {
      return () =>
        h('input', {
          checked: Boolean(props.checked),
          disabled: Boolean(props.disabled),
          onChange: (event: any) =>
            emit('update:checked', Boolean(event.target.checked)),
          type: 'checkbox',
        });
    },
  });
  const Input = defineComponent({
    name: 'AntInput',
    props: ['allowClear', 'placeholder', 'value'],
    emits: ['clear', 'press-enter', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('input', {
          class: 'ant-input',
          onInput: (event: any) => emit('update:value', event.target.value),
          onKeydown: (event: KeyboardEvent) => {
            if (event.key === 'Enter') {
              emit('press-enter', event);
            }
          },
          placeholder: props.placeholder,
          value: props.value ?? '',
        });
    },
  });
  const Select = defineComponent({
    name: 'AntSelect',
    props: [
      'disabled',
      'filterOption',
      'loading',
      'mode',
      'notFoundContent',
      'optionRender',
      'options',
      'placeholder',
      'showSearch',
      'value',
    ],
    emits: ['popup-scroll', 'search', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'select',
          {
            class: 'ant-select',
            disabled: Boolean(props.disabled),
            multiple: props.mode === 'multiple',
            onChange: (event: any) => {
              const target = event.target as HTMLSelectElement;
              if (props.mode === 'multiple') {
                emit(
                  'update:value',
                  Array.from(target.selectedOptions).map(
                    (option: HTMLOptionElement) => option.value,
                  ),
                );
                return;
              }
              emit('update:value', target.value);
            },
            value: props.value ?? '',
          },
          ((props.options ?? []) as { label?: unknown; value?: unknown }[]).map(
            (option) =>
              h(
                'option',
                { value: String(option.value) },
                typeof option.label === 'string'
                  ? option.label
                  : String(option.value),
              ),
          ),
        );
    },
  });
  const Tag = defineComponent({
    name: 'AntTag',
    props: ['closable', 'color'],
    emits: ['close'],
    setup(_: unknown, { slots }: any) {
      return () => h('span', { class: 'ant-tag' }, slots.default?.());
    },
  });
  const Spin = passthrough('AntSpin', ['delay', 'size', 'spinning', 'styles']);
  const Space = passthrough('AntSpace');
  const Popover = passthrough('AntPopover', ['trigger']);
  const Tooltip = passthrough('AntTooltip', ['placement', 'title']);
  const Skeleton = passthrough('AntSkeleton', ['active', 'paragraph']);
  const Empty = defineComponent({
    name: 'AntEmpty',
    props: ['description'],
    setup(props: any) {
      return () => h('div', { class: 'ant-empty' }, props.description);
    },
  });
  const Segmented = defineComponent({
    name: 'AntSegmented',
    props: ['options', 'value'],
    emits: ['change', 'update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h(
          'div',
          { class: 'ant-segmented' },
          ((props.options ?? []) as { label?: unknown; value: unknown }[]).map(
            (option) =>
              h(
                'button',
                {
                  'data-option': String(option.value),
                  onClick: () => emit('update:value', option.value),
                  type: 'button',
                },
                typeof option.label === 'string'
                  ? option.label
                  : String(option.value),
              ),
          ),
        );
    },
  });
  const Dropdown = defineComponent({
    name: 'AntDropdown',
    props: ['menu', 'trigger'],
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: 'ant-dropdown' }, [
          slots.default?.(),
          ((props.menu?.items ?? []) as any[]).map((item) =>
            h(
              'button',
              {
                'data-menu-key': item.key,
                onClick: () => props.menu?.onClick?.({ key: item.key }),
                type: 'button',
              },
              item.label,
            ),
          ),
        ]);
    },
  });
  const Modal = Object.assign(
    defineComponent({
      name: 'AntModal',
      props: [
        'cancelText',
        'confirmLoading',
        'okText',
        'open',
        'title',
        'width',
      ],
      emits: ['cancel', 'ok', 'update:open'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          props.open
            ? h('div', { class: 'ant-modal' }, [
                h('div', { class: 'ant-modal-title' }, props.title),
                slots.default?.(),
                h(
                  'button',
                  {
                    'data-modal-action': 'cancel',
                    onClick: () => emit('cancel'),
                    type: 'button',
                  },
                  props.cancelText,
                ),
                h(
                  'button',
                  {
                    'data-modal-action': 'ok',
                    disabled: Boolean(props.confirmLoading),
                    onClick: () => emit('ok'),
                    type: 'button',
                  },
                  props.okText,
                ),
              ])
            : null;
      },
    }),
    { confirm: antdvModalConfirm },
  );
  const Drawer = defineComponent({
    name: 'AntDrawer',
    props: ['closable', 'maskClosable', 'open', 'title', 'width'],
    emits: ['close', 'update:open'],
    setup(props: any, { slots }: any) {
      return () =>
        props.open
          ? h('div', { class: 'ant-drawer' }, [
              h('div', { class: 'ant-drawer-title' }, props.title),
              slots.default?.(),
            ])
          : null;
    },
  });
  const Radio = defineComponent({
    name: 'AntRadio',
    props: ['value'],
    setup(_: unknown, { slots }: any) {
      return () => h('label', slots.default?.());
    },
  });
  const RadioGroup = defineComponent({
    name: 'AntRadioGroup',
    props: ['value'],
    emits: ['update:value'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: 'ant-radio-group' }, slots.default?.());
    },
  });
  const Pagination = defineComponent({
    name: 'AntPagination',
    props: [
      'current',
      'pageSize',
      'pageSizeOptions',
      'showSizeChanger',
      'showTotal',
      'total',
    ],
    emits: ['change', 'show-size-change'],
    setup: () => () => h('div', { class: 'ant-pagination' }),
  });
  return {
    Button,
    Card,
    Checkbox,
    Drawer,
    Dropdown,
    Empty,
    Input,
    Modal,
    Pagination,
    Popover,
    Radio,
    RadioGroup,
    Segmented,
    Select,
    Skeleton,
    Space,
    Spin,
    Tag,
    Tooltip,
  };
}

export function createIconStubs() {
  const icon = (name: string) =>
    defineComponent({
      name,
      setup: () => () => h('span', { 'data-icon': name }),
    });
  return {
    ApiOutlined: icon('ApiOutlined'),
    AppstoreOutlined: icon('AppstoreOutlined'),
    BarsOutlined: icon('BarsOutlined'),
    ClusterOutlined: icon('ClusterOutlined'),
    CodeOutlined: icon('CodeOutlined'),
    EllipsisOutlined: icon('EllipsisOutlined'),
    ExclamationCircleOutlined: icon('ExclamationCircleOutlined'),
    FileSearchOutlined: icon('FileSearchOutlined'),
    MoreOutlined: icon('MoreOutlined'),
    ReloadOutlined: icon('ReloadOutlined'),
    TeamOutlined: icon('TeamOutlined'),
    ThunderboltOutlined: icon('ThunderboltOutlined'),
    ToolOutlined: icon('ToolOutlined'),
  };
}

export function createIconifyStub() {
  return defineComponent({
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => h('span', { class: 'iconify' }),
  });
}

export function installWindowStubs() {
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: messageSpies,
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: windowModalConfirm },
  });
}
