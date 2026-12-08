import type { ID } from '@/api/common';
import type { User } from '@/api/system/user/model';

import { ref } from 'vue';

import { userList } from '@/api/system/user';

export interface UserOption {
  label: string;
  value: ID;
}

/**
 * 用户远程选项：按 id 回填已有选择，按关键词增量搜索，避免一次加载全量用户。
 */
export function useUserOptions() {
  const options = ref<UserOption[]>([]);
  const loading = ref(false);

  function merge(users: User[]) {
    const existing = new Map(options.value.map((item) => [item.value, item]));
    for (const user of users) {
      const value = String(user.userId);
      if (!/^[1-9]\d*$/.test(value)) {
        continue;
      }
      existing.set(value, {
        label: user.nickName
          ? `${user.nickName}(${user.userName})`
          : user.userName,
        value,
      });
    }
    options.value = [...existing.values()];
  }

  async function loadByIds(ids: ID[]) {
    const wanted = [
      ...new Set(ids.map(String).filter((id) => /^[1-9]\d*$/.test(id))),
    ];
    if (wanted.length === 0) {
      return;
    }
    loading.value = true;
    try {
      const batches: string[][] = [];
      for (let index = 0; index < wanted.length; index += 100) {
        batches.push(wanted.slice(index, index + 100));
      }
      const results = await Promise.all(
        batches.map((batch) =>
          userList({
            pageNum: 1,
            pageSize: batch.length,
            userIds: batch.join(','),
          }),
        ),
      );
      for (const result of results) {
        merge(result.rows ?? []);
      }
    } finally {
      loading.value = false;
    }
  }

  async function search(keyword: string) {
    loading.value = true;
    try {
      const result = await userList({
        keyword: keyword?.trim() || undefined,
        pageNum: 1,
        pageSize: 20,
      });
      merge(result.rows ?? []);
    } finally {
      loading.value = false;
    }
  }

  return { loadByIds, loading, options, search };
}
