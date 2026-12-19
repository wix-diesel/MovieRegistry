export const isFriendCode = (value: string) => /^[0-9A-F]{16}$/.test(value)

/** QRの画像は端末内だけで処理し、フレンドコード以外の内容を受け付けない。 */
export async function scanFriendCode(file: File) {
  if (file.size > 12 * 1024 * 1024 || !/^image\/(png|jpeg|webp)$/.test(file.type)) return null
  const bitmap = await createImageBitmap(file)
  try {
    const scale = Math.min(1, 1280 / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    const context = canvas.getContext('2d')
    if (!context) return null
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    const { default: jsQR } = await import('jsqr')
    const { data, width, height } = context.getImageData(0, 0, canvas.width, canvas.height)
    const value = jsQR(data, width, height)?.data
    return value && isFriendCode(value) ? value : null
  } finally {
    bitmap.close()
  }
}
