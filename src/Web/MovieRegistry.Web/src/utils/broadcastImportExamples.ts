export const BROADCAST_IMPORT_EXAMPLE = JSON.stringify({
  items: [{
    tmdbId: 550, band: 'BS', channelName: 'WOWOWシネマ', channelNumber: '193ch',
    startsAt: '2026-12-01T21:00:00+09:00', endsAt: '2026-12-01T23:00:00+09:00',
    audio: 'Subtitled', isFree: false, quality: 'HD', programUrl: null,
  }],
}, null, 2)

export const BROADCAST_CSV_EXAMPLE = `tmdbId,title,band,channelName,channelNumber,startsAt,endsAt
550,ファイト・クラブ,BS,WOWOWシネマ,193ch,2026-12-01 21:00,2026-12-01 23:00`
