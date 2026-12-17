import type { DeptTree, User } from '@/api/system/user/model';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  createUserSelectorSource,
  isUserInactive,
  toUserItem,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '../sources/user';

const mocks = vi.hoisted(() => ({
  getDeptTree: vi.fn(),
  hasAccessByCodes: vi.fn(),
  userList: vi.fn(),
}));

vi.mock('@/api/system/user', () => ({
  getDeptTree: mocks.getDeptTree,
  userList: mocks.userList,
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: mocks.hasAccessByCodes }),
}));

const t = (key: string) => key;

function user(overrides: Partial<User> = {}): User {
  return {
    nickName: '张三',
    phoneNumber: '13800000000',
    status: '0',
    userId: '1',
    userName: 'zhangsan',
    ...overrides,
  } as User;
}

function deptTree(): DeptTree[] {
  return [
    {
      children: [
        {
          id: 2,
          key: '2',
          label: '研发部',
          parentId: 1,
          weight: 1,
        } as DeptTree,
      ],
      id: 1,
      key: '1',
      label: '总部',
      parentId: 0,
      weight: 0,
    } as DeptTree,
  ];
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.hasAccessByCodes.mockImplementation((codes: string[]) =>
    codes.includes('system:user:list'),
  );
});

describe('用户选择器条目映射', () => {
  it('拼接展示信息并保留原始行', () => {
    const item = toUserItem(user({ nickName: '', userName: 'zhangsan' }));

    expect(item.key).toBe('1');
    expect(item.label).toBe('zhangsan');
    expect(item.description).toBe('zhangsan · 13800000000');
    expect(item.status).toBe('0');
    expect(item.disabled).toBe(false);
    expect(item.raw).toMatchObject({ userId: '1' });
  });

  it('默认将停用用户置灰，筛选场景可关闭置灰', () => {
    const stopped = user({ status: '1' });

    expect(isUserInactive(stopped)).toBe(true);
    expect(toUserItem(stopped).disabled).toBe(true);
    expect(toUserItem(stopped, { disableInactive: false }).disabled).toBe(
      false,
    );
    expect(toUserItem(user()).disabled).toBe(false);
    expect(
      isUserInactive(user({ status: undefined as unknown as string })),
    ).toBe(false);
  });

  it('提供状态筛选项、状态列与用户文案', () => {
    expect(userStatusOptions(t)).toEqual([
      { label: 'pages.components.userSelect.statusNormal', value: '0' },
      { label: 'pages.components.userSelect.statusDisabled', value: '1' },
    ]);
    expect(userSelectorColumns(t).map((column) => column.key)).toEqual([
      'label',
      'status',
    ]);
    expect(userSelectorLabels(t)).toEqual({
      keywordPlaceholder: 'pages.components.userSelect.keywordPlaceholder',
      multiTitle: 'pages.components.userSelect.multiTitle',
      title: 'pages.components.userSelect.title',
    });
  });
});

describe('用户选择器数据源', () => {
  it('权限、能力与分组树映射', async () => {
    mocks.getDeptTree.mockResolvedValue(deptTree());
    const source = createUserSelectorSource();

    expect(source.id).toBe('admin-user');
    expect(source.available?.()).toBe(true);
    expect(source.capabilities).toEqual({ group: true, resolve: true });
    await expect(source.groups?.()).resolves.toEqual([
      {
        children: [{ children: undefined, key: '2', label: '研发部' }],
        key: '1',
        label: '总部',
      },
    ]);
  });

  it('无用户列表权限时声明不可用', () => {
    mocks.hasAccessByCodes.mockReturnValue(false);
    const source = createUserSelectorSource();

    expect(source.available?.()).toBe(false);
  });

  it('按 key 回显用户并收敛页大小', async () => {
    mocks.userList.mockResolvedValue({
      rows: [user({ status: '1', userId: '2' })],
      total: 1,
    });
    const source = createUserSelectorSource();

    await expect(source.resolve([])).resolves.toEqual([]);
    expect(mocks.userList).not.toHaveBeenCalled();

    const rows = await source.resolve(['2']);
    expect(mocks.userList).toHaveBeenCalledWith({
      pageNum: 1,
      pageSize: 20,
      userIds: '2',
    });
    expect(rows).toHaveLength(1);
    expect(rows[0]).toMatchObject({
      disabled: true,
      key: '2',
      status: '1',
    });
  });

  it('搜索查询完整映射筛选条件与停用策略', async () => {
    mocks.userList.mockResolvedValue({
      rows: [user(), user({ status: '1', userId: '2' })],
      total: 5,
    });
    const source = createUserSelectorSource();

    const result = await source.search({
      allowKeys: ['5', '6'],
      excludeKeys: ['7', '8'],
      groupId: '3',
      keyword: '张',
      pageNum: 2,
      pageSize: 20,
      status: '0',
    });

    expect(mocks.userList).toHaveBeenCalledWith({
      deptId: '3',
      excludeUserIds: '7,8',
      keyword: '张',
      pageNum: 2,
      pageSize: 20,
      status: '0',
      userIds: '5,6',
    });
    expect(result.total).toBe(5);
    expect(result.rows.map((row) => row.key)).toEqual(['1', '2']);
    expect(result.rows[1]?.disabled).toBe(true);
  });

  it('筛选场景关闭停用置灰且不下发空条件', async () => {
    mocks.userList.mockResolvedValue({
      rows: [user({ status: '1' })],
      total: 1,
    });
    const source = createUserSelectorSource({ disableInactive: false });

    const result = await source.search({ pageNum: 1, pageSize: 20 });

    expect(mocks.userList).toHaveBeenCalledWith({
      deptId: undefined,
      excludeUserIds: undefined,
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
      status: undefined,
      userIds: undefined,
    });
    expect(result.rows[0]?.disabled).toBe(false);
  });
});
