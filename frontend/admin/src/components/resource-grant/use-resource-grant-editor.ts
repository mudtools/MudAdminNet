import type {
  ResourceAccessSchema,
  ResourceGrantActionOption,
  ResourceGrantConfig,
  ResourceGrantInheritedGroup,
  ResourceGrantItemPayload,
} from '@/api/security/resource-grant';
import type { DeptTree } from '@/api/system/user/model';

import type { GrantEditorOption } from './resource-grant-utils';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { GrantSubject, hasAction } from '@/api/security/resource-grant';
import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree } from '@/api/system/user';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { isRequestNotifiedError } from '@/utils/http/error';
import { hydrateSelectorItems, readCachedItem } from '@mud/selectors';
import { useMudI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

import {
  buildGrantActions,
  collectNewUserKeys,
  findOptionLabel,
  flattenDepts,
  messageOf,
  toggleActionBits,
} from './resource-grant-utils';

export interface GrantEditorRow {
  actions: string;
  key: string;
  subjectId: string;
  subjectType: number;
}

interface ResourceGrantEditorProps {
  config?: null | ResourceGrantConfig;
  descriptor?: null | ResourceAccessSchema;
}

export function useResourceGrantEditor(props: ResourceGrantEditorProps) {
  const { t } = useMudI18n();

  const rows = ref<GrantEditorRow[]>([]);
  const roleOptions = ref<GrantEditorOption[]>([]);
  const deptOptions = ref<GrantEditorOption[]>([]);
  const inherited = ref<ResourceGrantInheritedGroup[]>([]);
  /** 继承授权里的用户主体只有 ID，水合完成后写入响应式映射驱动名称刷新 */
  const userLabels = ref<Record<string, string>>({});
  /** 用户主体走通用选择器：名称、搜索、部门树都由数据源提供 */
  const userSource = createUserSelectorSource();
  /** 批量追加用户的临时选择，追加完立即清空 */
  const batchUserIds = ref<string[]>([]);
  let rowSequence = 0;
  let lookupToken = 0;

  const actions = computed<ResourceGrantActionOption[]>(() =>
    buildGrantActions(props.descriptor),
  );

  const allowedSubjects = computed<number[]>(
    () => props.descriptor?.allowedSubjects ?? [],
  );

  const subjectOptions = computed(() => {
    const all = [
      {
        label: t('component.resourceGrant.subjectEveryone'),
        value: GrantSubject.Everyone,
      },
      {
        label: t('component.resourceGrant.subjectUser'),
        value: GrantSubject.User,
      },
      {
        label: t('component.resourceGrant.subjectDept'),
        value: GrantSubject.Dept,
      },
      {
        label: t('component.resourceGrant.subjectRole'),
        value: GrantSubject.Role,
      },
    ];
    return all.filter((item) => allowedSubjects.value.includes(item.value));
  });

  const canGrantUser = computed(() =>
    allowedSubjects.value.includes(GrantSubject.User),
  );

  watch(
    () => props.config,
    (config) => {
      rows.value = (config?.items ?? []).map((item) => ({
        actions: item.actions,
        key: `grant-${++rowSequence}`,
        subjectId: item.subjectId,
        subjectType: item.subjectType,
      }));
      inherited.value = config?.inherited ?? [];
      userLabels.value = {};
      void loadLookups();
    },
    { immediate: true },
  );

  async function loadLookups() {
    const token = ++lookupToken;
    // 继承授权里只有 ID，先用水合接口把用户名称写进选择器会话缓存
    const inheritedUserIds = [
      ...new Set(
        inherited.value
          .flatMap((group) => group.items)
          .filter((item) => item.subjectType === GrantSubject.User)
          .map((item) => item.subjectId)
          .filter(Boolean),
      ),
    ];
    try {
      // 角色与部门选项相互独立：一侧失败只降级为空列表，不连带丢掉另一侧
      const [roles, depts] = await Promise.all([
        roleOptionSelect().catch((caught) => {
          console.error(caught);
          return [];
        }),
        getDeptTree().catch((caught) => {
          console.error(caught);
          return [] as DeptTree[];
        }),
      ]);
      if (token !== lookupToken) {
        return;
      }
      roleOptions.value = roles.map((role) => ({
        label: role.roleName,
        value: String(role.roleId),
      }));
      deptOptions.value = flattenDepts(depts);
      if (inheritedUserIds.length > 0) {
        const hydrated = await hydrateSelectorItems(
          userSource,
          inheritedUserIds,
        ).catch((caught) => {
          console.error(caught);
          return null;
        });
        if (token !== lookupToken) {
          return;
        }
        if (hydrated) {
          userLabels.value = Object.fromEntries(
            hydrated.items.map((item) => [item.key, item.label]),
          );
        }
      }
    } catch (caught) {
      if (token === lookupToken && !isRequestNotifiedError(caught)) {
        message.error(
          messageOf(caught, t('component.resourceGrant.loadFailed')),
        );
      }
    }
  }

  onBeforeUnmount(() => {
    // 卸载后到达的 lookup 结果不得再写入状态
    lookupToken += 1;
  });

  function optionsFor(row: GrantEditorRow): GrantEditorOption[] {
    switch (row.subjectType) {
      case GrantSubject.Dept: {
        return deptOptions.value;
      }
      case GrantSubject.Everyone: {
        return [
          { label: t('component.resourceGrant.subjectEveryone'), value: '0' },
        ];
      }
      case GrantSubject.Role: {
        return roleOptions.value;
      }
      // 用户主体由选择器渲染，不走这里的静态选项
      default: {
        return [];
      }
    }
  }

  function handleTypeChange(row: GrantEditorRow, value: unknown) {
    row.subjectType = Number(value);
    row.subjectId = row.subjectType === GrantSubject.Everyone ? '0' : '';
  }

  function handleSubjectChange(row: GrantEditorRow, value: unknown) {
    row.subjectId = String(value ?? '');
  }

  /** 用户主体选择器是单值，但接口在退化态下可能抛数组 */
  function handleUserChange(
    row: GrantEditorRow,
    value: string | string[] | undefined,
  ) {
    if (Array.isArray(value)) {
      row.subjectId = value[0] ?? '';
    } else {
      row.subjectId = value ?? '';
    }
  }

  /** 批量选人：已存在的主体跳过，剩余每个用户追加一行 */
  function appendUsers(value: string | string[] | undefined) {
    const keys = Array.isArray(value) ? value : value ? [value] : [];
    const added = collectNewUserKeys(rows.value, keys, GrantSubject.User);
    for (const key of added) {
      rows.value.push({
        actions: actions.value[0]?.bit ?? '1',
        key: `grant-${++rowSequence}`,
        subjectId: key,
        subjectType: GrantSubject.User,
      });
    }
    batchUserIds.value = [];
    if (added.length < keys.length) {
      message.warning(t('component.resourceGrant.partialSkipped'));
    }
  }

  function addRow() {
    const subjectType = allowedSubjects.value.includes(GrantSubject.User)
      ? GrantSubject.User
      : allowedSubjects.value[0];
    // 描述符未声明任何可用主体类型时不追加空行，避免写入非法 subjectType
    if (subjectType === undefined) {
      return;
    }
    rows.value.push({
      actions: actions.value[0]?.bit ?? '1',
      key: `grant-${++rowSequence}`,
      subjectId: subjectType === GrantSubject.Everyone ? '0' : '',
      subjectType,
    });
  }

  function removeRow(row: GrantEditorRow) {
    rows.value = rows.value.filter((item) => item.key !== row.key);
  }

  function hasAll(row: GrantEditorRow) {
    return actions.value.every((action) => hasAction(row.actions, action.bit));
  }

  function toggleAll(row: GrantEditorRow) {
    const bits = actions.value.map((action) => action.bit);
    row.actions = toggleActionBits(row.actions, bits, !hasAll(row));
  }

  function inheritedActions(group: ResourceGrantInheritedGroup) {
    const mask = group.items.reduce(
      (acc, item) => acc | Number(item.actions),
      0,
    );
    return actions.value
      .filter((action) => (mask & Number(action.bit)) !== 0)
      .map((action) => action.label);
  }

  function inheritedSubjects(group: ResourceGrantInheritedGroup) {
    return group.items.map((item) =>
      subjectLabel(item.subjectType, item.subjectId),
    );
  }

  function subjectLabel(subjectType: number, subjectId: string) {
    if (subjectType === GrantSubject.Everyone) {
      return t('component.resourceGrant.subjectEveryone');
    }
    const options =
      subjectType === GrantSubject.Dept
        ? deptOptions.value
        : subjectType === GrantSubject.Role
          ? roleOptions.value
          : [];
    // 用户名称与选择器共享同一份会话缓存（查询/水合都会写入），未命中时回落 ID
    return (
      findOptionLabel(options, subjectId) ??
      userLabels.value[subjectId] ??
      readCachedItem(userSource.id, subjectId)?.label ??
      String(subjectId)
    );
  }

  function getItems(): ResourceGrantItemPayload[] {
    return rows.value.map((row) => ({
      actions: row.actions,
      subjectId: row.subjectId,
      subjectType: row.subjectType,
    }));
  }

  function validate(): null | string {
    if (rows.value.some((row) => !row.subjectId)) {
      return t('component.resourceGrant.subjectRequired');
    }
    if (rows.value.some((row) => Number(row.actions) === 0)) {
      return t('component.resourceGrant.actionRequired');
    }
    const keys = rows.value.map((row) => `${row.subjectType}:${row.subjectId}`);
    if (new Set(keys).size !== keys.length) {
      return t('component.resourceGrant.duplicateSubject');
    }
    return null;
  }

  return {
    actions,
    addRow,
    appendUsers,
    batchUserIds,
    canGrantUser,
    getItems,
    handleSubjectChange,
    handleTypeChange,
    handleUserChange,
    hasAll,
    inherited,
    inheritedActions,
    inheritedSubjects,
    optionsFor,
    removeRow,
    roleOptions,
    rows,
    subjectOptions,
    t,
    toggleAll,
    userSelectorColumns,
    userSelectorLabels,
    userSource,
    userStatusOptions,
    validate,
  };
}
