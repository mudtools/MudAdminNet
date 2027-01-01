import type { AiToolItem } from '@/api/ai/tool/model';

import { describe, expect, it } from 'vitest';

import {
  buildRoleToolGroups,
  checkedToolKeysForRole,
  computeRoleChanges,
  computeRoleGrantDelta,
  countKeyDiff,
} from '../role-assignment-model';
import {
  activeRoleCount,
  availableEffectKinds,
  builtinToolCount,
  countPendingSuperAdmin,
  countToolGroups,
  countToolsByCategory,
  createDefaultToolFilters,
  enabledRoleGrants,
  filterToolItems,
  grantableTools,
  hasActiveToolFilters,
  hasInvalidGrants,
  invalidRoleGrants,
  normalizeToolFilters,
  selectToolItems,
  shouldGroupToolCards,
  sortToolItems,
  toolFiltersFromQuery,
  toolFiltersToQuery,
  toolGrantState,
  toolGroupKey,
} from '../tool-filter';
import { mergeRoleSelectOptions } from '../use-role-options';
import { makeTool } from './tool-test-kit';

const builtin = makeTool({
  categoryCode: 'builtin',
  description: '获取当前登录用户',
  displayName: '当前用户信息',
  name: 'get_current_user',
  requiresGrant: false,
  toolKey: 'builtin:get_current_user',
});
const search = makeTool({
  description: '检索文档',
  displayName: '文档检索',
  effectKind: 'read',
  name: 'search_documents',
  roleGrants: [{ roleId: '5', roleName: '管理员', state: 'enabled' }],
  toolKey: 'business:search_documents',
});
const legacy = makeTool({
  displayName: '历史工具',
  name: 'legacy_tool',
  roleGrants: [
    { roleId: '9', roleName: '已停用角色', state: 'disabled' },
    { roleId: '10', state: 'missing' },
  ],
  toolKey: 'business:legacy_tool',
});
const weather = makeTool({
  categoryCode: 'mcp',
  displayName: 'weather_query',
  effectKind: 'network',
  groupName: '天气服务',
  name: 'weather_query',
  toolKey: 'mcp:1:weather_query',
});

const allTools: AiToolItem[] = [builtin, search, legacy, weather];

describe('工具筛选纯函数', () => {
  it('规范化筛选值：缺失或非法值回落默认，合法值保留', () => {
    expect(normalizeToolFilters(null)).toEqual(createDefaultToolFilters());
    expect(
      normalizeToolFilters({
        category: 'unknown',
        effect: 'unknown',
        grantState: 'unknown',
        keyword: 123,
        sort: 'unknown',
      }),
    ).toEqual({
      category: 'all',
      effect: 'all',
      grantState: 'all',
      keyword: '123',
      sort: 'default',
    });
    expect(
      normalizeToolFilters({
        category: 'mcp',
        effect: 'network',
        grantState: 'invalidOnly',
        keyword: '天气',
        sort: 'pendingFirst',
      }),
    ).toEqual({
      category: 'mcp',
      effect: 'network',
      grantState: 'invalidOnly',
      keyword: '天气',
      sort: 'pendingFirst',
    });
  });

  it('授权状态口径：仅 enabled 计入有效数量，disabled 与 missing 均为失效', () => {
    expect(activeRoleCount(search)).toBe(1);
    expect(enabledRoleGrants(search)).toHaveLength(1);
    expect(hasInvalidGrants(search)).toBe(false);
    expect(invalidRoleGrants(legacy).map((grant) => grant.roleId)).toEqual([
      '9',
      '10',
    ]);
    expect(hasInvalidGrants(legacy)).toBe(true);
    expect(toolGrantState(builtin)).toBe('grantFree');
    expect(toolGrantState(search)).toBe('granted');
    expect(toolGrantState(legacy)).toBe('superAdminOnly');
    expect(countPendingSuperAdmin(allTools)).toBe(2);
  });

  it('按关键字、来源、效果与授权状态过滤', () => {
    const base = createDefaultToolFilters();
    expect(
      filterToolItems(allTools, { ...base, keyword: ' 文档 ' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['business:search_documents']);
    expect(
      filterToolItems(allTools, { ...base, keyword: '1:WEATHER' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['mcp:1:weather_query']);
    expect(
      filterToolItems(allTools, { ...base, category: 'mcp' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['mcp:1:weather_query']);
    expect(
      filterToolItems(allTools, { ...base, effect: 'read' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['business:search_documents']);
    expect(
      filterToolItems(allTools, { ...base, grantState: 'granted' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['business:search_documents']);
    expect(
      filterToolItems(allTools, { ...base, grantState: 'grantFree' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['builtin:get_current_user']);
    expect(
      filterToolItems(allTools, { ...base, grantState: 'superAdminOnly' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['business:legacy_tool', 'mcp:1:weather_query']);
    expect(
      filterToolItems(allTools, { ...base, grantState: 'invalidOnly' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual(['business:legacy_tool']);
  });

  it('排序：待处理优先按失效→仅超管→已授权→免授权，名称排序稳定', () => {
    const sorted = sortToolItems(allTools, 'pendingFirst');
    expect(sorted.map((item) => item.toolKey)).toEqual([
      'business:legacy_tool',
      'mcp:1:weather_query',
      'business:search_documents',
      'builtin:get_current_user',
    ]);
    expect(sortToolItems(allTools, 'default')).toBe(allTools);
    expect(
      sortToolItems(
        [
          makeTool({ displayName: 'Beta', name: 'b', toolKey: 'x:b' }),
          makeTool({ displayName: 'Alpha', name: 'a', toolKey: 'x:a' }),
        ],
        'nameAsc',
      ).map((item) => item.name),
    ).toEqual(['a', 'b']);
  });

  it('本地全量筛选入口接受原始筛选对象并应用排序，且能判定是否存在活跃筛选', () => {
    expect(
      selectToolItems(allTools, { sort: 'pendingFirst' }).map(
        (item) => item.toolKey,
      ),
    ).toEqual([
      'business:legacy_tool',
      'mcp:1:weather_query',
      'business:search_documents',
      'builtin:get_current_user',
    ]);
    expect(selectToolItems(allTools, { category: 'unknown' })).toHaveLength(4);
    expect(hasActiveToolFilters(createDefaultToolFilters())).toBe(false);
    expect(
      hasActiveToolFilters({ ...createDefaultToolFilters(), keyword: ' ' }),
    ).toBe(false);
    expect(
      hasActiveToolFilters({ ...createDefaultToolFilters(), keyword: '文档' }),
    ).toBe(true);
    expect(
      hasActiveToolFilters({
        ...createDefaultToolFilters(),
        grantState: 'granted',
      }),
    ).toBe(true);
  });

  it('来源分面计数忽略来源维度但保留其他条件', () => {
    const counts = countToolsByCategory(allTools, {
      ...createDefaultToolFilters(),
      category: 'mcp',
    });
    expect(counts).toMatchObject({
      all: 4,
      builtin: 1,
      business: 2,
      mcp: 1,
      skill: 0,
    });
    const keywordCounts = countToolsByCategory(allTools, {
      ...createDefaultToolFilters(),
      keyword: '文档',
    });
    expect(keywordCounts).toMatchObject({ all: 1, business: 1, mcp: 0 });
  });

  it('只列出数据中实际存在的效果类型，保持协议顺序', () => {
    expect(availableEffectKinds(allTools)).toEqual(['read', 'network']);
    expect(availableEffectKinds([builtin])).toEqual([]);
  });

  it('可授权工具与内置工具分离，并计算角色已生效工具键', () => {
    expect(grantableTools(allTools).map((item) => item.toolKey)).toEqual([
      'business:search_documents',
      'business:legacy_tool',
      'mcp:1:weather_query',
    ]);
    expect(builtinToolCount(allTools)).toBe(1);
    expect(checkedToolKeysForRole(allTools, '5')).toEqual([
      'business:search_documents',
    ]);
    expect(checkedToolKeysForRole(allTools, '9')).toEqual([]);
  });

  it('单工具角色差集比较与键集合差量计数', () => {
    expect(computeRoleChanges(['5', '6'], ['6', '7'])).toEqual({
      addedIds: ['7'],
      removedIds: ['5'],
    });
    expect(computeRoleChanges(['5'], ['5'])).toEqual({
      addedIds: [],
      removedIds: [],
    });
    expect(countKeyDiff(['a', 'b'], ['b', 'c', 'd'])).toEqual({
      added: 2,
      removed: 1,
    });
  });

  it('按角色批量差集只增删目标角色，跳过内置工具与无关工具', () => {
    const deltas = computeRoleGrantDelta(allTools, '5', [
      'business:search_documents',
      'business:legacy_tool',
      'mcp:1:weather_query',
      'builtin:get_current_user',
    ]);
    expect(deltas).toEqual([
      { addRoleIds: ['5'], toolKey: 'business:legacy_tool' },
      { addRoleIds: ['5'], toolKey: 'mcp:1:weather_query' },
    ]);
    expect(
      computeRoleGrantDelta(allTools, '5', ['business:legacy_tool']),
    ).toEqual([
      { removeRoleIds: ['5'], toolKey: 'business:search_documents' },
      { addRoleIds: ['5'], toolKey: 'business:legacy_tool' },
    ]);
  });

  it('按角色配置分组：排除内置工具、按来源与分组聚合，计数基于组内全部可授权工具', () => {
    const groups = buildRoleToolGroups(
      allTools,
      { category: 'all', keyword: '', visibility: 'all' },
      ['business:search_documents'],
    );
    expect(groups.map((group) => group.key)).toEqual([
      'business::',
      'mcp::天气服务',
    ]);
    expect(groups[0]).toMatchObject({
      checkedCount: 1,
      totalCount: 2,
      groupName: '',
    });
    expect(groups[1]).toMatchObject({
      checkedCount: 0,
      totalCount: 1,
      groupName: '天气服务',
    });
    const keywordGroups = buildRoleToolGroups(
      allTools,
      { category: 'all', keyword: 'weather', visibility: 'all' },
      ['business:search_documents'],
    );
    expect(keywordGroups).toHaveLength(1);
    expect(keywordGroups[0]?.key).toBe('mcp::天气服务');
    expect(keywordGroups[0]?.checkedCount).toBe(0);
    const grantedGroups = buildRoleToolGroups(
      allTools,
      { category: 'all', keyword: '', visibility: 'granted' },
      ['business:search_documents'],
    );
    expect(
      grantedGroups.map((group) => group.tools.map((t) => t.name)),
    ).toEqual([['search_documents']]);
    const ungrantedGroups = buildRoleToolGroups(
      allTools,
      { category: 'business', keyword: '', visibility: 'ungranted' },
      ['business:search_documents'],
    );
    expect(
      ungrantedGroups.map((group) => group.tools.map((t) => t.name)),
    ).toEqual([['legacy_tool']]);
  });

  it('角色下拉选项合并保留已选角色标签且去重', () => {
    const known = new Map([
      ['7', { id: '7', name: '审计角色', code: 'audit' }],
    ]);
    expect(
      mergeRoleSelectOptions(
        [{ id: '5', name: '管理员', code: 'admin' }],
        known,
        ['5', '7', '8'],
      ),
    ).toEqual([
      { label: '管理员', value: '5' },
      { label: '审计角色', value: '7' },
      { label: '8', value: '8' },
    ]);
  });

  it('从路由 query 初始化筛选：仅接受合法枚举值，缺失或非法回落默认', () => {
    expect(toolFiltersFromQuery(undefined)).toEqual(createDefaultToolFilters());
    expect(toolFiltersFromQuery({})).toEqual(createDefaultToolFilters());
    expect(
      toolFiltersFromQuery({
        category: 'unknown',
        grantState: 'unknown',
        keyword: 123,
      }),
    ).toEqual(createDefaultToolFilters());
    expect(
      toolFiltersFromQuery({
        category: 'mcp',
        grantState: 'superAdminOnly',
        keyword: '天气',
      }),
    ).toEqual({
      ...createDefaultToolFilters(),
      category: 'mcp',
      grantState: 'superAdminOnly',
      keyword: '天气',
    });
  });

  it('筛选序列化到 query：仅写非默认值，默认值不污染地址栏', () => {
    expect(toolFiltersToQuery(createDefaultToolFilters())).toEqual({});
    expect(
      toolFiltersToQuery({
        ...createDefaultToolFilters(),
        category: 'business',
        effect: 'read',
        grantState: 'granted',
        keyword: '  文档  ',
        sort: 'nameAsc',
      }),
    ).toEqual({
      category: 'business',
      grantState: 'granted',
      keyword: '文档',
    });
  });

  it('卡片分组规则：仅默认排序且来源为全部或 MCP 时启用', () => {
    const defaults = createDefaultToolFilters();
    expect(shouldGroupToolCards(defaults)).toBe(true);
    expect(shouldGroupToolCards({ ...defaults, category: 'mcp' })).toBe(true);
    expect(shouldGroupToolCards({ ...defaults, category: 'business' })).toBe(
      false,
    );
    expect(shouldGroupToolCards({ ...defaults, sort: 'pendingFirst' })).toBe(
      false,
    );
  });

  it('分组键与分组计数：MCP 按服务名分组，其余按来源大类', () => {
    expect(toolGroupKey(weather, 'mcp')).toBe('天气服务');
    expect(toolGroupKey(weather, 'all')).toBe('mcp');
    expect(toolGroupKey(search, 'all')).toBe('business');
    expect(countToolGroups(allTools, 'all')).toEqual({
      builtin: 1,
      business: 2,
      mcp: 1,
    });
    expect(countToolGroups([weather], 'mcp')).toEqual({ 天气服务: 1 });
  });
});
