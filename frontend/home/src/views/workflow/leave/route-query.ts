import type { LocationQuery } from 'vue-router';

export function readBusinessId(value: unknown): string | undefined {
  return typeof value === 'string' && value ? value : undefined;
}

export function withoutBusinessId(query: LocationQuery): LocationQuery {
  const result = { ...query };
  delete result.businessId;
  return result;
}
