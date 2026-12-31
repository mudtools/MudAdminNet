import { describe, expect, it } from 'vitest';

import { useNamespace } from '../use-namespace';

describe('useNamespace', () => {
  it('按 BEM 规则拼接块、元素、修饰符与状态类', () => {
    const ns = useNamespace('button');

    expect(ns.b()).toBe(`${ns.namespace}-button`);
    expect(ns.b('group')).toBe(`${ns.namespace}-button-group`);
    expect(ns.e('icon')).toBe(`${ns.namespace}-button__icon`);
    expect(ns.e()).toBe('');
    expect(ns.m('primary')).toBe(`${ns.namespace}-button--primary`);
    expect(ns.m()).toBe('');
    expect(ns.be('group', 'icon')).toBe(
      `${ns.namespace}-button-group__icon`,
    );
    expect(ns.em('icon', 'small')).toBe(
      `${ns.namespace}-button__icon--small`,
    );
    expect(ns.bm('group', 'primary')).toBe(
      `${ns.namespace}-button-group--primary`,
    );
    expect(ns.bem('group', 'icon', 'small')).toBe(
      `${ns.namespace}-button-group__icon--small`,
    );
    expect(ns.is('disabled')).toBe('is-disabled');
    expect(ns.is('disabled', true)).toBe('is-disabled');
    expect(ns.is('disabled', false)).toBe('');
  });

  it('缺少后缀或修饰符的组合返回空串', () => {
    const ns = useNamespace('input');
    expect(ns.be('group')).toBe('');
    expect(ns.em('prefix')).toBe('');
    expect(ns.bm('group')).toBe('');
    expect(ns.bem('group', 'prefix')).toBe('');
  });

  it('CSS 变量名与对象转换忽略空值', () => {
    const ns = useNamespace('dialog');
    expect(ns.cssVarName('bg')).toBe(`--${ns.namespace}-bg`);
    expect(ns.cssVarBlockName('padding')).toBe(
      `--${ns.namespace}-dialog-padding`,
    );
    expect(ns.cssVar({ bg: '#fff', color: '' })).toEqual({
      [`--${ns.namespace}-bg`]: '#fff',
    });
    expect(ns.cssVarBlock({ padding: '8px', radius: '' })).toEqual({
      [`--${ns.namespace}-dialog-padding`]: '8px',
    });
  });
});
