import { getDictData } from '@/api/core/dict';
import { UnauthorizedException } from '@mud/contracts/http';
import { useDictStore } from '@mud/stores';

/**
 * 字典选项取数器（与管理端同口径）：先读 store 缓存，未命中再拉取并写回。
 * 共享业务组件（SearchForm 的字典字段）通过 bootstrap 注入的 resolver 调用。
 */
export function getDictOptions(dictType: string) {
  const {
    dictRequestCache,
    getDictOptions: readCache,
    setDictInfo,
  } = useDictStore();
  const cached = readCache(dictType);

  if (cached.length === 0 && !dictRequestCache.has(dictType)) {
    dictRequestCache.set(
      dictType,
      getDictData(dictType)
        .then((rows) => {
          setDictInfo(dictType, rows);
        })
        .catch((error) => {
          // 401 时清缓存，下次登录重新取；其他错误保留占位避免无限重试
          if (error instanceof UnauthorizedException) {
            dictRequestCache.delete(dictType);
          }
        }),
    );
  }

  return cached;
}
