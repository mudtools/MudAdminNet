import {
  CLIENT_PLATFORM_OPTIONS,
  resolveClientPlatformLabel,
} from '@/utils/client-platform';
import { CLIENT_IDS } from '@mud/foundation';
import { describe, expect, it } from 'vitest';

import { columns, resolveOsListLabel } from '../data';

const t = (key: string) => `t:${key}`;

function columnByField(field: string) {
  return (columns ?? []).find((column: any) => column.field === field) as any;
}

describe('登录日志列定义与展示映射', () => {
  it('平台映射覆盖内置三端且未知客户端回退原始标识', () => {
    expect(resolveClientPlatformLabel(CLIENT_IDS.admin, t)).toBe(
      't:pages.common.platformAdmin',
    );
    expect(resolveClientPlatformLabel(CLIENT_IDS.biz, t)).toBe(
      't:pages.common.platformBiz',
    );
    expect(resolveClientPlatformLabel(CLIENT_IDS.app, t)).toBe(
      't:pages.common.platformApp',
    );
    expect(resolveClientPlatformLabel('custom-client', t)).toBe(
      'custom-client',
    );
    expect(resolveClientPlatformLabel(undefined, t)).toBe('-');
  });

  it('平台筛选选项值唯一来源于 CLIENT_IDS', () => {
    expect(CLIENT_PLATFORM_OPTIONS.map((option) => option.value)).toEqual([
      CLIENT_IDS.admin,
      CLIENT_IDS.biz,
      CLIENT_IDS.app,
    ]);
  });

  it('列表操作系统列仅截取首个系统，无分隔符时保持原值', () => {
    expect(resolveOsListLabel('Windows 10 or Windows Server 2016')).toBe(
      'Windows 10',
    );
    expect(resolveOsListLabel('macOS')).toBe('macOS');
    expect(resolveOsListLabel()).toBe('');
  });

  it('设备类型列消费字典且平台列调用统一映射', () => {
    const deviceTypeColumn = columnByField('deviceType');
    expect(deviceTypeColumn).toBeTruthy();
    expect(typeof deviceTypeColumn.slots?.default).toBe('function');

    const platformColumn = columnByField('clientKey');
    expect(typeof platformColumn.slots?.default).toBe('function');
  });

  it('长字段列配置溢出提示且表头/内容对齐一致', () => {
    for (const field of ['ipaddr', 'loginLocation', 'browser', 'os', 'msg']) {
      const column = columnByField(field);
      expect(column.showOverflow).toBe('tooltip');
      expect(column.align).toBe('center');
      expect(column.headerAlign).toBe('center');
    }

    expect(columnByField('userName').sortable).toBe(true);
    expect(columnByField('loginTime').sortable).toBe(true);
    expect(columnByField('loginTime').width).toBeGreaterThanOrEqual(160);
  });
});
