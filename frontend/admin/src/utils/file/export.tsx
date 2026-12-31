import { ref } from 'vue';

import { $t } from '@/locales';
import { isRequestNotifiedError } from '@/utils/http/error';
import { useRequest } from 'alova/client';
import { Button } from 'antdv-next';
import dayjs from 'dayjs';

import { downloadByData } from './download';

/**
 * 导出接口的最小形状：接收筛选参数，返回二进制（`commonExport` 封装）。
 * 不放宽到具体 api 类型，避免新增导出接口时被旧签名卡住。
 */
export type ExportBlobApi = (data?: any) => Promise<any>;

export interface ExportBlobFuncOptions {
  /** 本地回退文件名（需自带扩展名）；响应头带 Content-Disposition 时以后端文件名为准 */
  fileName?: string;
  data?: any;
}

/** 从响应头解析 RFC 5987 文件名（后端 ASP.NET Core File(...) 生成） */
function parseContentDispositionFileName(
  headers: Record<string, any> | undefined,
): string | undefined {
  const disposition =
    headers?.['content-disposition'] ??
    (typeof headers?.get === 'function'
      ? headers.get('content-disposition')
      : undefined);
  if (typeof disposition !== 'string') {
    return undefined;
  }
  const encoded = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(disposition);
  if (encoded?.[1]) {
    try {
      return decodeURIComponent(encoded[1].trim());
    } catch {
      return encoded[1].trim();
    }
  }
  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(disposition);
  return plain?.[1]?.trim();
}

/** 兼容两种返回形态：原生 Response（含 headers）或纯 Blob */
function extractBlob(result: any): Blob {
  return result instanceof Blob ? result : (result?.data as Blob);
}

export function useBlobExport(api: ExportBlobApi) {
  const exportLoading = ref(false);

  const { send, abort } = useRequest(api as any, { immediate: false });

  async function exportBlob(options: ExportBlobFuncOptions) {
    const { fileName, data } = options;

    const hide = window.message.loading({
      content: (
        <div class="flex items-center gap-10">
          <span>{$t('common.export.loading')}</span>
          <Button
            color="default"
            onClick={() => {
              abort();
              hide();
              window.message.info($t('common.export.canceled'));
            }}
            size="small"
            variant="outlined"
          >
            {$t('pages.common.cancel')}
          </Button>
        </div>
      ),
      duration: 9999,
    });

    exportLoading.value = true;
    try {
      const result = await send(data ?? {});
      const blob = extractBlob(result);
      // 后端文件名（含扩展名）优先：与 Display:TimeZone 时间戳口径一致
      const serverFileName = parseContentDispositionFileName(result?.headers);
      downloadByData(blob, serverFileName ?? (fileName || '导出数据'));
    } catch (error) {
      console.error(error);
      // 取消与请求层已提示的异常不再弹失败提示，避免与「已取消」或服务端原因叠加
      if (!isRequestNotifiedError(error)) {
        window.message.error($t('common.export.failed'));
      }
    } finally {
      hide();
      exportLoading.value = false;
    }
  }

  /**
   * 构建导出文件名  放在这里的好处是可以做国际化文案
   * @param module 模块名称
   * @returns 导出文件名
   */
  function buildExportFileName(module: string, extension = 'xlsx') {
    return `${module} ${$t('common.export.title')} - ${dayjs().valueOf()}.${extension}`;
  }

  return {
    exportBlob,
    exportLoading,
    buildExportFileName,
  };
}
