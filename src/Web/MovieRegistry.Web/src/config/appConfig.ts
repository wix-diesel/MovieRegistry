const DEFAULT_APP_TITLE = 'Movie Registry'

const configuredTitle = import.meta.env.VITE_APP_TITLE?.trim()

export const APP_TITLE =
  configuredTitle && configuredTitle.length > 0
    ? configuredTitle
    : DEFAULT_APP_TITLE

export const buildPageTitle = (suffix?: string): string => {
  if (!suffix || suffix.trim().length === 0) {
    return APP_TITLE
  }

  return `${APP_TITLE} | ${suffix.trim()}`
}