import type { ID, PageQuery, PageResult } from '@/api/common';

import type { Spel } from './model';

import { runtime } from '@/runtime';

export function spelList(params?: PageQuery) {
  return runtime.http.get<PageResult<Spel>>('/workflow/spel/list', { params });
}

export function spelInfo(id: ID) {
  return runtime.http.get<Spel>(`/workflow/spel/${id}`);
}

export function spelAdd(data: Partial<Spel>) {
  return runtime.http.postWithMsg<Spel>('/workflow/spel', data);
}

export function spelUpdate(data: Partial<Spel>) {
  return runtime.http.putWithMsg<Spel>('/workflow/spel', data);
}

export function spelDelete(ids: ID[]) {
  return runtime.http.deleteWithMsg<Spel>(`/workflow/spel/${ids}`);
}
