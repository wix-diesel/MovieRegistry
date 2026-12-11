import type { ImportTaskStatusValue } from '../../models/importTask'
import { getStatusMeta } from '../../utils/importTaskStatusMeta'
import '../../styles/import-task.css'

export function ImportTaskStatus({ status }: { status: ImportTaskStatusValue }) {
  const { cls, icon, label, spin } = getStatusMeta(status)
  return (
    <span className={`settings-chip ${cls}`}>
      <span className={`material-symbols-outlined${spin ? ' import-task-spin' : ''}`} aria-hidden="true">{icon}</span>
      {label}
    </span>
  )
}
