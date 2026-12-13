import type { ImportTaskStatus, ImportTaskStatusValue } from '../models/importTask'

type StatusMeta = { icon: string; label: string; cls: string; spin: boolean }

const UNKNOWN_STATUS_META: StatusMeta = {
  icon: 'help',
  label: '不明',
  cls: 'mbr-status-badge--unknown',
  spin: false,
}

const STATUS_META_BY_STATUS: Record<ImportTaskStatus, StatusMeta> = {
  Ready: {
    icon: 'hourglass_empty',
    label: '処理待ち',
    cls: 'mbr-status-badge--ready',
    spin: false,
  },
  InProgress: {
    icon: 'sync',
    label: '処理中',
    cls: 'mbr-status-badge--inprogress',
    spin: true,
  },
  Completed: {
    icon: 'check_circle',
    label: '処理完了',
    cls: 'mbr-status-badge--completed',
    spin: false,
  },
  Error: {
    icon: 'warning',
    label: 'エラー',
    cls: 'mbr-status-badge--error',
    spin: false,
  },
  Unknown: UNKNOWN_STATUS_META,
  Canceled: {
    icon: 'cancel',
    label: 'キャンセル済み',
    cls: 'mbr-status-badge--canceled',
    spin: false,
  },
}

const STATUS_BY_NUMERIC_VALUE: Record<number, ImportTaskStatus> = {
  0: 'Ready',
  1: 'InProgress',
  2: 'Completed',
  3: 'Error',
  4: 'Unknown',
  5: 'Canceled',
}

export const normalizeImportTaskStatus = (status: ImportTaskStatusValue): ImportTaskStatus => {
  if (typeof status === 'number') {
    return STATUS_BY_NUMERIC_VALUE[status] ?? 'Unknown'
  }

  if (typeof status === 'string') {
    const numericStatus = Number(status)
    if (Number.isInteger(numericStatus) && status.trim() !== '') {
      return STATUS_BY_NUMERIC_VALUE[numericStatus] ?? 'Unknown'
    }

    const statusKey = Object.keys(STATUS_META_BY_STATUS).find(
      key => key.toLowerCase() === status.toLowerCase(),
    )
    return (statusKey as ImportTaskStatus | undefined) ?? 'Unknown'
  }

  return 'Unknown'
}

/** ステータスに対応するアイコン・ラベル・CSSクラスを返す */
export const getStatusMeta = (status: ImportTaskStatusValue): StatusMeta =>
  STATUS_META_BY_STATUS[normalizeImportTaskStatus(status)] ?? UNKNOWN_STATUS_META
