interface SettingsCardProps {
  icon: string
  title: string
  description: string
  onActivate: () => void
}

export function SettingsCard({ icon, title, description, onActivate }: SettingsCardProps) {
  return (
    <button type="button" className="settings-card" onClick={onActivate}>
      <span className="material-symbols-outlined" aria-hidden="true">{icon}</span>
      <strong>{title}</strong>
      <span className="settings-help">{description}</span>
    </button>
  )
}
