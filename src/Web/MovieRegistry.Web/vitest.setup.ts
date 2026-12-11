import '@testing-library/jest-dom'
import { cleanup } from '@testing-library/react'
import { afterEach } from 'vitest'

// DOM の実装にないダイアログの開閉をテスト用に補う。
if (typeof HTMLDialogElement !== 'undefined') {
  const dialog = HTMLDialogElement.prototype
  if (typeof dialog.showModal !== 'function') {
    Object.defineProperty(dialog, 'showModal', {
      configurable: true,
      writable: true,
      value(this: HTMLDialogElement) {
        this.open = true
      },
    })
  }
  if (typeof dialog.close !== 'function') {
    Object.defineProperty(dialog, 'close', {
      configurable: true,
      writable: true,
      value(this: HTMLDialogElement) {
        this.open = false
      },
    })
  }
}

afterEach(() => {
  cleanup()
})
