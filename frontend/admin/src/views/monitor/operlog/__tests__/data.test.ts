import type { OperationLog } from '@/api/monitor/operlog/model';

import { CLIENT_IDS } from '@mud/foundation';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  columns,
  renderOperation,
  renderSourceTerminal,
  renderTarget,
} from '../data';

vi.mock('@/utils/render', () => ({
  renderDict: (value: string, dictName: string) => `dict:${dictName}:${value}`,
}));

vi.mock('@vueuse/core', () => ({
  useClipboard: () => ({ copy: vi.fn() }),
}));

beforeEach(() => {
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: { success: vi.fn() },
  });
});

function log(partial: Partial<OperationLog>): OperationLog {
  return {
    businessType: 0,
    costTime: 0,
    operId: '1',
    status: 0,
    title: '',
    ...partial,
  } as OperationLog;
}

function findVNode(node: any, predicate: (item: any) => boolean): any {
  if (node == null || typeof node === 'boolean') {
    return null;
  }
  if (Array.isArray(node)) {
    for (const item of node) {
      const hit = findVNode(item, predicate);
      if (hit) {
        return hit;
      }
    }
    return null;
  }
  if (typeof node === 'object') {
    if (predicate(node)) {
      return node;
    }
    const children = node.children;
    if (typeof children === 'function') {
      return findVNode(children(), predicate);
    }
    if (
      children &&
      typeof children === 'object' &&
      typeof children.default === 'function'
    ) {
      const hit = findVNode(children.default(), predicate);
      if (hit) {
        return hit;
      }
    }
    return findVNode(children, predicate);
  }
  return null;
}

function columnByField(field: string) {
  return (columns ?? []).find((column: any) => column.field === field) as any;
}

function collectText(node: any): string {
  if (node == null || typeof node === 'boolean') {
    return '';
  }
  if (typeof node === 'string' || typeof node === 'number') {
    return String(node);
  }
  if (typeof node === 'function') {
    return collectText(node());
  }
  if (Array.isArray(node)) {
    return node.map(collectText).join('');
  }
  if (typeof node === 'object') {
    const children = node.children;
    if (
      children &&
      typeof children === 'object' &&
      !Array.isArray(children) &&
      typeof children !== 'string'
    ) {
      return Object.values(children as Record<string, any>)
        .map(collectText)
        .join('');
    }
    return collectText(children);
  }
  return '';
}

describe('操作日志列渲染', () => {
  it('「操作动作」列拼接模块与动作', () => {
    expect(
      renderOperation(log({ title: '用户管理', action: '重置密码' })),
    ).toBe('用户管理 · 重置密码');
  });

  it('动作缺失时只显示模块', () => {
    expect(renderOperation(log({ title: '用户管理' }))).toBe('用户管理');
    expect(renderOperation(log({ title: '' }))).toBe('-');
  });

  it('「操作对象」列拼接类型与标识', () => {
    expect(renderTarget(log({ targetType: '用户', targetId: '9' }))).toBe(
      '用户:9',
    );
    expect(renderTarget(log({ targetType: '用户' }))).toBe('用户');
    expect(renderTarget(log({ targetId: '9' }))).toBe('9');
    expect(renderTarget(log({}))).toBe('-');
  });
});

describe('操作日志列定义', () => {
  it('列字段与标题键均不重复，操作动作与最右操作列语义区分', () => {
    const list = (columns ?? []).filter((column: any) => column.field);
    const fields = list.map((column: any) => column.field);
    expect(new Set(fields).size).toBe(fields.length);

    const titles = (columns ?? [])
      .map((column: any) => column.title)
      .filter((title: any) => typeof title === 'string');
    expect(new Set(titles).size).toBe(titles.length);

    expect(columnByField('action').title).toBe('pages.monitor.operlog.action');
    expect(columnByField('businessType').title).toBe(
      'pages.monitor.operlog.businessType',
    );
    expect(columnByField('operation').title).toBe('pages.common.action');
  });

  it('来源终端列消费平台名与设备类型字典，未知客户端回退原文', () => {
    const column = columnByField('clientKey');
    expect(column.title).toBe('pages.monitor.operlog.sourceTerminal');

    const known = renderSourceTerminal(
      log({ clientKey: CLIENT_IDS.app, deviceType: 'app' }),
    );
    expect(known.tooltip).toBe('mud-app-2026 / app');
    expect(collectText(known.content)).toContain('移动端');
    expect(collectText(known.content)).toContain('dict:sys_device_type:app');

    const unknown = renderSourceTerminal(log({ clientKey: 'custom-client' }));
    expect(unknown.tooltip).toBe('custom-client');
    expect(collectText(unknown.content)).toContain('custom-client');

    const empty = renderSourceTerminal(log({}));
    expect(empty.tooltip).toBe('-');
    expect(collectText(empty.content)).toContain('-');
  });

  it('失败状态使用 Tooltip 展示失败原因，缺省走兜底文案；成功状态不包裹', () => {
    const statusColumn = columnByField('status');
    const failed = statusColumn.slots.default({
      row: log({ errorMsg: '密码错误', status: 1 }),
    });
    expect(failed.props.title).toBe('密码错误');

    const fallback = statusColumn.slots.default({
      row: log({ status: 1 }),
    });
    expect(fallback.props.title).toBe('操作失败（服务端未返回具体原因）');

    const success = statusColumn.slots.default({
      row: log({ status: 0 }),
    });
    expect(success).toBe('dict:sys_common_status:0');
  });

  it('操作时间与耗时支持远程排序，耗时空值安全显示占位符', () => {
    const operTime = columnByField('operTime');
    expect(operTime.title).toBe('pages.monitor.operlog.operTime');
    expect(operTime.sortable).toBe(true);

    const costTime = columnByField('costTime');
    expect(costTime.title).toBe('pages.monitor.operlog.cost');
    expect(costTime.sortable).toBe(true);
    expect(costTime.formatter({ cellValue: 120 })).toBe('120 ms');
    expect(costTime.formatter({ cellValue: null })).toBe('-');
    expect(costTime.formatter({ cellValue: undefined })).toBe('-');
  });

  it('追踪 ID 列展示短标识与完整 Tooltip', () => {
    const traceColumn = columnByField('traceId');
    const vnode = traceColumn.slots.default({
      row: log({ traceId: 'abcdef1234567890' }),
    });
    expect(vnode.props.title).toBe('abcdef1234567890');
    expect(collectText(vnode)).toContain('abcdef12…');

    const empty = traceColumn.slots.default({ row: log({}) });
    expect(empty).toBe('-');
  });

  it('复制追踪 ID 的点击阻止冒泡，避免误触发行勾选', () => {
    const vnode = columnByField('traceId').slots.default({
      row: log({ traceId: 'abcdef1234567890' }),
    });
    const link = findVNode(vnode, (node) => node.type === 'a');
    expect(link).toBeTruthy();

    const stopPropagation = vi.fn();
    link.props.onClick({ stopPropagation });

    expect(stopPropagation).toHaveBeenCalledTimes(1);
  });

  it('所有列对齐一致、长文本溢出提示、最右操作列固定宽度', () => {
    const all = columns ?? [];
    for (const column of all as any[]) {
      expect(column.align).toBe('center');
      expect(column.headerAlign).toBe('center');
    }
    for (const field of ['action', 'targetId', 'operName', 'operIp']) {
      expect(columnByField(field).showOverflow).toBe('tooltip');
    }
    const operation = columnByField('operation');
    expect(operation.fixed).toBe('right');
    expect(operation.width).toBe(80);
    expect(operation.resizable).toBe(false);
  });
});
