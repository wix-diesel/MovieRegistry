import type { SyntheticEvent } from 'react'
import { describe, expect, it } from 'vitest'
import {
  IMAGE_ACCEPT,
  MAX_IMAGE_FILE_SIZE,
  NO_IMAGE_SRC,
  checkImageFile,
  handleImageError,
  validateImageFile,
} from '../../src/constants/image'

const buildFile = (type: string, size: number): File => {
  const file = new File([''], 'sample', { type })
  Object.defineProperty(file, 'size', { value: size })
  return file
}

// onError の対象となる <img> を模したイベントを作る
const buildErrorEvent = (src: string) => {
  const image = document.createElement('img')
  image.src = src
  return { currentTarget: image } as SyntheticEvent<HTMLImageElement>
}

describe('handleImageError', () => {
  it('読み込みに失敗した画像を代替画像へ差し替える', () => {
    const event = buildErrorEvent('https://example.com/broken.png')

    handleImageError(event)

    expect(new URL(event.currentTarget.src).pathname).toBe(NO_IMAGE_SRC)
  })

  // 代替画像自体が 404 の環境で onError が繰り返し発火し続けるのを防ぐ。
  // 同じ値の再代入は結果が変わらず検出できないため、代入回数そのものを数える。
  it('すでに代替画像を指している場合は src を再代入しない', () => {
    const image = document.createElement('img')
    image.src = NO_IMAGE_SRC
    const currentSrc = image.src

    let assignments = 0
    Object.defineProperty(image, 'src', {
      get: () => currentSrc,
      set: () => {
        assignments += 1
      },
      configurable: true,
    })

    handleImageError({ currentTarget: image } as SyntheticEvent<HTMLImageElement>)

    expect(assignments).toBe(0)
  })
})

describe('checkImageFile / validateImageFile', () => {
  it('許可された形式かつ上限以内なら問題なしとする', () => {
    const file = buildFile('image/png', 1024)

    expect(checkImageFile(file)).toBeNull()
    expect(validateImageFile(file)).toBeNull()
  })

  it('非対応の形式を検出する', () => {
    const file = buildFile('image/gif', 1024)

    expect(checkImageFile(file)).toBe('unsupported-type')
    expect(validateImageFile(file)).toContain('非対応のファイル形式です')
  })

  it('上限を超えるサイズを検出する', () => {
    const file = buildFile('image/png', MAX_IMAGE_FILE_SIZE + 1)

    expect(checkImageFile(file)).toBe('too-large')
    expect(validateImageFile(file)).toBe('ファイルサイズが 10 MB を超えています。')
  })
})

describe('IMAGE_ACCEPT', () => {
  it('許可タイプから生成され、ズレが起きない', () => {
    expect(IMAGE_ACCEPT).toBe('image/jpeg,image/png,image/bmp,image/webp')
  })
})
