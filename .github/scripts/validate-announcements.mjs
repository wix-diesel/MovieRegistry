import { lstat, readFile, readdir, realpath } from 'node:fs/promises'
import { join } from 'node:path'
import { parseAnnouncementIndex } from '../../src/Web/MovieRegistry.Web/src/announcements/indexData.ts'

async function requireFile(root, name) {
  const path = join(root, name)
  if (!(await lstat(path)).isFile() || await realpath(path) !== path) {
    throw new Error('通常ファイルを指定してください: ' + name)
  }
}

async function validate(directory) {
  const root = await realpath(directory)
  await requireFile(root, 'index.json')
  const entries = parseAnnouncementIndex(JSON.parse(await readFile(join(root, 'index.json'), 'utf8')))
  const files = new Set(entries.map(entry => entry.file))

  let media = []
  try {
    media = await readdir(join(root, 'articles/media'))
  } catch (error) {
    if (error.code !== 'ENOENT') throw error
  }
  for (const name of media) {
    if (!/^[a-z0-9][a-z0-9_-]{0,99}\.(?:png|jpe?g|webp|gif|avif)$/i.test(name) || name !== name.trim()) {
      throw new Error('画像ファイル名が不正です: ' + name)
    }
    files.add('articles/media/' + name)
  }

  for (const file of files) await requireFile(root, file)
  for (const file of [...files].sort()) console.log(file)
}

try {
  await validate(process.argv[2] ?? 'announcements')
} catch (error) {
  console.error('お知らせコンテンツの検証に失敗しました。', error.message)
  process.exitCode = 1
}
