/**
 * 移动端控件映射单测：白名单控件归一、选项清洗与不支持降级。
 */

import type { RuleNode } from '@mud/workflow/core';

import { normalizeOptions, resolveControl } from '@/services/start-form';
import { describe, expect, it } from 'vitest';

function resolve(type: string, node: RuleNode = {}, props: RuleNode = {}) {
  return resolveControl(type, node, props);
}

describe('resolveControl 控件映射', () => {
  it('基础输入类控件映射到端内类型', () => {
    expect(resolve('input').control).toBe('text');
    expect(resolve('input', {}, { type: 'textarea' }).control).toBe('textarea');
    expect(resolve('input', {}, { type: 'password' }).control).toBe('password');
    expect(resolve('inputNumber').control).toBe('number');
    expect(resolve('switch').control).toBe('switch');
    expect(resolve('rate').control).toBe('rate');
    expect(resolve('slider').control).toBe('slider');
    expect(resolve('upload').control).toBe('upload');
    expect(resolve('upload').multiple).toBe(true);
    expect(resolve('billCode').control).toBe('billCode');
  });

  it('日期/时间按 type 与 range 区分单值与区间', () => {
    expect(resolve('datePicker').control).toBe('date');
    expect(resolve('datePicker', {}, { type: 'daterange' }).control).toBe(
      'dateRange',
    );
    expect(resolve('timePicker').control).toBe('time');
    expect(resolve('timePicker', {}, { multiple: true }).control).toBe(
      'timeRange',
    );
    expect(resolve('datePicker', {}, { range: true }).multiple).toBe(true);
  });

  it('单选/多选按 multiple 决定 single / multi', () => {
    expect(resolve('select').control).toBe('single');
    expect(resolve('select', {}, { multiple: true }).control).toBe('multi');
    expect(resolve('checkbox').control).toBe('multi');
    expect(resolve('radio').control).toBe('single');
  });
});

describe('resolveControl 选项来源', () => {
  it('静态选项带来源标记', () => {
    const result = resolve('radio', {
      options: [{ label: '是', value: 'Y' }],
    });
    expect(result.optionSource).toEqual({ kind: 'static' });
    expect(result.options).toEqual([{ label: '是', value: 'Y' }]);
  });

  it('字典选择缺少字典类型时降级', () => {
    const result = resolve('dictSelect');
    expect(result.control).toBe('unsupported');
    expect(result.unsupportedReason).toBe('字典选择缺少字典类型配置');
  });

  it('远程选择校验数据源登记键', () => {
    expect(
      resolve('remoteSelect', {}, { sourceKey: 'erp_goods' }).optionSource,
    ).toEqual({ kind: 'remote', sourceKey: 'erp_goods' });
    expect(resolve('remoteSelect', {}, { sourceKey: '1bad' }).control).toBe(
      'unsupported',
    );
  });

  it('办理人选择区分用户与部门', () => {
    expect(resolve('userSelect').optionSource).toEqual({
      handlerType: '用户',
      kind: 'handler',
    });
    expect(resolve('deptSelect').optionSource).toEqual({
      handlerType: '部门',
      kind: 'handler',
    });
    expect(resolve('deptSelect', {}, { multiple: true }).control).toBe('multi');
  });

  it('树形选择仅在单层数据时可渲染', () => {
    expect(
      resolve('aTreeSelect', { options: [{ label: 'A', value: 'a' }] }).control,
    ).toBe('single');
    expect(
      resolve('aTreeSelect', {
        options: [{ label: 'A', value: 'a', children: [] }],
      }).unsupportedReason,
    ).toBe('树形选择的层级数据暂不支持在移动端填写');
  });

  it('区间滑块降级', () => {
    expect(resolve('slider', {}, { range: true }).control).toBe('unsupported');
  });
});

describe('resolveControl 不支持降级', () => {
  it('已知类型给出中文原因', () => {
    expect(resolve('tree').unsupportedReason).toBe('树形控件');
    expect(resolve('signaturePad').unsupportedReason).toBe('手写签名');
    expect(resolve('fcEditor').unsupportedReason).toBe('富文本');
    expect(resolve('aTransfer').unsupportedReason).toBe('穿梭框');
    expect(resolve('cascader').unsupportedReason).toBe('级联选择');
    expect(resolve('tableForm').unsupportedReason).toBe('表格表单');
  });

  it('未知类型给出带类型名的中文原因', () => {
    expect(resolve('mystery').unsupportedReason).toBe(
      'mystery 控件暂不支持在移动端填写',
    );
  });
});

describe('normalizeOptions', () => {
  it('保留 label/value/disabled，非法项被丢弃', () => {
    expect(
      normalizeOptions([
        { label: '是', value: 'Y' },
        { label: '', value: 'N', disabled: true },
        { label: '坏', value: { deep: 1 } },
        'not-an-object',
      ]),
    ).toEqual([
      { label: '是', value: 'Y' },
      { label: 'N', value: 'N', disabled: true },
    ]);
  });

  it('非数组返回空', () => {
    expect(normalizeOptions(undefined)).toEqual([]);
  });
});
