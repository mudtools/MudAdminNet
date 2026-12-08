import type { VxeGridProps, VxeGridPropTypes } from 'vxe-table';

import { getCurrentInstance, reactive, toRaw, watch } from 'vue';

import { mergeWithArrayOverride } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { cloneDeep } from 'lodash-es';
import { VxeUI } from 'vxe-table';

import { tableSeachClass } from '../business/styles';
import { setupVbenVxeTable } from './init';

import 'vxe-table/styles/cssvar.scss';
import 'vxe-pc-ui/styles/cssvar.scss';
import './style.css';
import './checkbox.css';

/**
 * 合并默认值
 * @param gridOptions
 * @returns
 */
export function withDefaultVxeGridOptions<T extends Record<string, any>>(
  gridOptions: VxeGridProps<T>,
) {
  const globalGridConfig = VxeUI.getConfig().grid ?? {};
  const options = reactive(
    cloneDeep(
      mergeWithArrayOverride({}, toRaw(gridOptions), toRaw(globalGridConfig)),
    ),
  ) as VxeGridProps<T>;

  // 列标题支持直接写 i18n key：集中翻译并监听语言切换，页面无需各自写响应式重建。
  // 非 key（自定义菜单名等）经 t() 原样返回，对未迁移页面零副作用。
  if (getCurrentInstance()) {
    // 单元测试可能未安装 i18n 插件，取不到实例时跳过翻译即可
    let i18n: null | {
      locale: unknown;
      t: (key: string) => unknown;
    } = null;
    try {
      i18n = useI18n() as unknown as {
        locale: unknown;
        t: (key: string) => unknown;
      };
    } catch {
      i18n = null;
    }
    const safeI18n = i18n;
    if (safeI18n) {
      const t = (key: string) => safeI18n.t(key) as string;
      const titles: Array<{ column: { title?: string }; key: string }> = [];
      collectI18nTitles(options.columns, titles);
      for (const item of titles) {
        item.column.title = t(item.key);
      }
      if (titles.length > 0) {
        watch(
          () => (safeI18n.locale as { value?: string }).value,
          () => {
            for (const item of titles) {
              item.column.title = t(item.key);
            }
          },
        );
      }
    }
  }

  return options;
}

function collectI18nTitles(
  columns: unknown,
  result: Array<{
    column: { children?: unknown; title?: string };
    key: string;
  }>,
) {
  if (!Array.isArray(columns)) {
    return;
  }
  for (const column of columns) {
    if (!column || typeof column !== 'object') {
      continue;
    }
    if (
      typeof column.title === 'string' &&
      column.title.includes('.') &&
      column.title.trim().length > 0
    ) {
      result.push({ column, key: column.title });
    }
    collectI18nTitles(column.children, result);
  }
}

export { useDualViewList } from './use-dual-view-list';
export type {
  DualViewListResult,
  DualViewMode,
  DualViewPage,
  DualViewTableActions,
  UseDualViewListOptions,
} from './use-dual-view-list';

export { resolveQueryFormValues, useTableQuery } from './use-table-query';
export type { VxeTableSearchFormInstance } from './use-table-query';

export { tableSeachClass };

/**
 * 通用的 排序参数添加到请求参数中
 * @param params 请求参数
 * @param sortList vxe-table的排序参数
 */
export function addSortParams(
  params: Record<string, any>,
  sortList: VxeGridPropTypes.ProxyAjaxQuerySortCheckedParams[],
) {
  // 这里是排序取消 length为0 就不添加参数了
  if (sortList.length === 0) {
    return;
  }
  // 支持单/多字段排序
  const orderByColumn = sortList.map((item) => item.field).join(',');
  const isAsc = sortList.map((item) => item.order).join(',');
  params.orderByColumn = orderByColumn;
  params.isAsc = isAsc;
}

setupVbenVxeTable({
  configVxeTable: (vxeUI) => {
    vxeUI.setConfig({
      grid: {
        align: 'center',
        // https://vxetable.cn/#/component/table/base/border
        border: 'inner',
        minHeight: 180,
        formConfig: {
          // 全局禁用vxe-table的内置表单
          enabled: false,
        },
        proxyConfig: {
          autoLoad: true,
          response: {
            result: 'rows',
            total: 'total',
            list: 'rows',
          },
          showActiveMsg: true,
          showResponseMsg: false,
        },
        // 溢出展示形式
        showOverflow: true,
        pagerConfig: {
          // 默认条数
          pageSize: 10,
          background: true,
          className: 'mt-2 w-full',
          layouts: [
            'Total',
            'Sizes',
            'Home',
            'PrevJump',
            'PrevPage',
            'Number',
            'NextPage',
            'NextJump',
            'End',
            // 总页数（自定义文案「共 N 页」，默认布局只会显示一个光秃秃的数字）
            'PageCount',
            // 「前往 __ 页」跳转输入框
            'FullJump',
          ],
          // 分页可选条数
          pageSizes: [10, 20, 30],
          size: 'mini',
          slots: {
            pageCount: ({ pageCount }: { pageCount: number }) =>
              `共 ${pageCount} 页`,
          },
        },
        rowConfig: {
          // 鼠标移入行显示 hover 样式
          isHover: true,
          // 点击行高亮
          isCurrent: false,
          /**
           * vxe和popconfirm混合使用 即删除操作 会一直获取第一页的对应row 而非当前页对应的row
           * 在dev是正常的 打包后会复现
           * 必须给row设置key来解决 暂时未知到底是vxe还是antdv或者vite的问题
           * - 已经确认是antdv-next问题  https://github.com/antdv-next/antdv-next/issues/576
           * >= 1.3.4 可以不设置这个参数(false)
           */
          useKey: true,
        },
        columnConfig: {
          // 可拖拽列宽
          resizable: true,
        },
        // 右上角工具栏
        toolbarConfig: {
          // 自定义列
          custom: true,
          customOptions: {
            icon: 'vxe-icon-setting',
          },
          // 最大化
          zoom: true,
          // 刷新
          refresh: true,
          refreshOptions: {
            // 默认为reload 修改为在当前页刷新
            code: 'query',
          },
        },
        // 圆角按钮
        round: true,
        // 表格尺寸
        size: 'medium',
        customConfig: {
          // 表格右上角自定义列配置 是否保存到localStorage
          // 必须存在id参数才能使用
          storage: false,
        },
      },
    });

    // 这里可以自行扩展 vxe-table 的全局配置，比如自定义格式化
    // vxeUI.formats.add
  },
});
