export const buildPageNumberWindow = (
  currentPage: number,
  totalPages: number,
  maxVisible = 5,
): number[] => {
  if (totalPages <= 0) {
    return []
  }

  const safeCurrent = Math.min(Math.max(currentPage, 1), totalPages)
  const visible = Math.min(Math.max(maxVisible, 1), totalPages)
  const half = Math.floor(visible / 2)

  let start = safeCurrent - half
  let end = start + visible - 1

  if (start < 1) {
    start = 1
    end = visible
  }

  if (end > totalPages) {
    end = totalPages
    start = Math.max(1, end - visible + 1)
  }

  return Array.from({ length: end - start + 1 }, (_, index) => start + index)
}
