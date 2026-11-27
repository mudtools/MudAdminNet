import { runtime } from '@/runtime';

export interface CommandStats {
  name: string;
  value: string;
}

export interface RedisInfo {
  [key: string]: string;
}

export interface CacheInfo {
  commandStats: CommandStats[];
  dbSize: number;
  info: RedisInfo;
}

/**
 *
 * @returns redis信息
 */
export function redisCacheInfo() {
  return runtime.http.get<CacheInfo>('/monitor/cache');
}
