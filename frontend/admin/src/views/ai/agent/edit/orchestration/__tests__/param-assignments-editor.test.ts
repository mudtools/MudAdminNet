import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { mount } from '@vue/test-utils';

import { Input, Select } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import ParamAssignmentsEditor from '../params/param-assignments-editor.vue';

vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const meta = {
  key: 'assignments',
  kind: 'array',
  required: false,
  enumOptions: [],
  itemEnumOptions: [],
  arrayItemKind: 'object',
  multiline: false,
  raw: {
    type: 'array',
    items: {
      type: 'object',
      properties: {
        type: {
          type: 'string',
          enum: ['string', 'number'],
          'x-ui': { enumLabels: { string: '文本', number: '数值' } },
        },
      },
    },
  },
} satisfies WorkflowParamMeta;

describe('param-assignments-editor', () => {
  it('编辑行字段与追加变量始终回写对象数组而非 [object Object]', async () => {
    const wrapper = mount(ParamAssignmentsEditor, {
      props: {
        meta,
        params: {
          assignments: [
            { name: 'result', type: 'string', valueTemplate: 'prefix:' },
          ],
        },
      },
      global: { stubs: { Input: true, Select: true } },
    });

    const emitAndSync = async (index: number, value: string) => {
      const before = wrapper.emitted('update:modelValue')?.length ?? 0;
      await wrapper
        .findAllComponents(Input)
        [index]?.vm.$emit('update:value', value);
      const payload = wrapper.emitted('update:modelValue')?.at(-1)?.[0];
      expect((wrapper.emitted('update:modelValue')?.length ?? 0) > before).toBe(
        true,
      );
      await wrapper.setProps({
        params: { assignments: payload as Record<string, unknown>[] },
      });
    };

    await emitAndSync(0, 'summary');
    const currentAssignments = (
      wrapper.props('params') as { assignments: Array<Record<string, unknown>> }
    ).assignments;
    expect(currentAssignments[0]).toMatchObject({
      name: 'summary',
      type: 'string',
    });

    const selects = wrapper.findAllComponents(Select);
    expect(selects[0]?.props('options')).toEqual([
      { label: '文本', value: 'string' },
      { label: '数值', value: 'number' },
    ]);
    await selects[0]?.vm.$emit('update:value', 'number');
    await wrapper.setProps({
      params: {
        assignments: wrapper
          .emitted('update:modelValue')
          ?.at(-1)?.[0] as Record<string, unknown>[],
      },
    });

    await emitAndSync(1, '{{sys.query}}');
    const payload = wrapper.props('params').assignments as Array<
      Record<string, unknown>
    >;
    expect(payload[0]).toEqual({
      name: 'summary',
      type: 'number',
      valueTemplate: '{{sys.query}}',
    });
    expect(JSON.stringify(payload)).not.toContain('[object Object]');

    await wrapper.findAll('a-button').at(-1)?.trigger('click');
    const addedPayload = wrapper
      .emitted('update:modelValue')
      ?.at(-1)?.[0] as Array<Record<string, unknown>>;
    expect(addedPayload).toHaveLength(2);
    expect(
      addedPayload.every((item) => typeof item === 'object' && item !== null),
    ).toBe(true);
  });

  it('变量插入后清空下拉选中态，可连续插入同一变量', async () => {
    const wrapper = mount(ParamAssignmentsEditor, {
      props: {
        meta,
        params: {
          assignments: [
            { name: 'result', type: 'string', valueTemplate: 'a:' },
          ],
        },
      },
      global: { stubs: { Input: true, Select: true } },
    });
    const insertSelect = wrapper.findAllComponents(Select)[1];
    expect(insertSelect?.props('value')).toBeNull();
    await insertSelect?.vm.$emit('update:value', '{{item}}');
    let payload = wrapper.emitted('update:modelValue')?.at(-1)?.[0] as Array<
      Record<string, unknown>
    >;
    expect(payload[0]?.valueTemplate).toBe('a:{{item}}');
    await wrapper.setProps({ params: { assignments: payload } });
    await wrapper
      .findAllComponents(Select)[1]
      ?.vm.$emit('update:value', '{{item}}');
    payload = wrapper.emitted('update:modelValue')?.at(-1)?.[0] as Array<
      Record<string, unknown>
    >;
    expect(payload[0]?.valueTemplate).toBe('a:{{item}}{{item}}');
  });
});
