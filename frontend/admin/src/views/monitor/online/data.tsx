import type { VxeGridProps } from 'vxe-table';

import { renderBrowserIcon, renderOsIcon } from '@/utils/render';
import { dateCell } from '@mud/foundation';

/**
 * 登录时间单元格
 *
 * 后端 long→string 契约会把毫秒时间戳序列化成字符串（如 "1795325906138"），
 * 直接交给 dateCell 会被 dayjs 当作日期字符串解析，显示成 1769 年这类错误值。
 * 数字字符串先转毫秒数字，非数字（ISO 时间）保持原样。
 */
function loginTimeCell({ cellValue }: { cellValue?: number | string }) {
    if (cellValue === undefined || cellValue === null || cellValue === '') {
        return '';
    }
    const millis = typeof cellValue === 'string' ? Number(cellValue) : cellValue;
    return dateCell({
        cellValue: Number.isFinite(millis) ? millis : cellValue,
    });
}

export const columns: VxeGridProps['columns'] = [
    {
        type: 'seq',
        title: 'pages.common.serial',
        width: 60,
        align: 'center',
    },
    {
        title: 'pages.monitor.online.platform',
        field: 'deviceType',
        width: 90,
    },
    {
        title: 'pages.monitor.online.account',
        field: 'userName',
        width: 120,
    },
    {
        title: 'pages.monitor.online.deptName',
        field: 'deptName',
        width: 120,
    },
    {
        title: 'pages.monitor.online.ipaddr',
        field: 'ipaddr',
        width: 120,
    },
    {
        title: 'pages.monitor.online.loginLocation',
        field: 'loginLocation',
        minWidth: 120,
    },
    {
        title: 'pages.monitor.online.browser',
        field: 'browser',
        width: 120,
        slots: {
            default: ({ row }) => {
                return (
                    <div class="flex items-center justify-center gap-[6px]">
                        {renderBrowserIcon(row.browser, 'shrink-0')}
                        {row.browser}
                    </div>
                );
            },
        },
    },
    {
        title: 'pages.monitor.online.os',
        field: 'os',
        width: 120,
        slots: {
            default: ({ row }) => {
                /**
                 *  Windows 10 or Windows Server 2016 太长了 分割一下 详情依旧能看到详细的
                 */
                let value = row.os;
                if (value) {
                    const split = value.split(' or ');
                    if (split.length === 2) {
                        value = split[0];
                    }
                }
                return (
                    <div class="flex items-center justify-center gap-[6px]">
                        {renderOsIcon(row.os, 'shrink-0')}
                        {value}
                    </div>
                );
            },
        },
    },
    {
        title: 'pages.monitor.online.loginTime',
        field: 'loginTime',
        width: 160,
        formatter: loginTimeCell,
    },
    {
        // isCurrent 由后端按「同账号且同设备标识（或令牌）」口径判定，个人中心与本页共用该列
        title: 'pages.monitor.online.current',
        field: 'isCurrent',
        width: 90,
        align: 'center',
        slots: { default: 'current' },
    },
    {
        field: 'action',
        fixed: 'right',
        slots: { default: 'action' },
        title: 'pages.common.action',
        resizable: false,
        width: 'auto',
    },
];
