using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    /// <summary>
    /// 言語コード（ISO 639-1）
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum LanguageCode
    {
        /// <summary>アファール語</summary>
        aa,
        /// <summary>アブハズ語</summary>
        ab,
        /// <summary>アヴェスタ語</summary>
        ae,
        /// <summary>アフリカーンス語</summary>
        af,
        /// <summary>アカン語</summary>
        ak,
        /// <summary>アムハラ語</summary>
        am,
        /// <summary>アラゴン語</summary>
        an,
        /// <summary>アラビア語</summary>
        ar,
        /// <summary>アッサム語</summary>
        @as,
        /// <summary>アヴァール語</summary>
        av,
        /// <summary>アイマラ語</summary>
        ay,
        /// <summary>アゼルバイジャン語</summary>
        az,
        /// <summary>バシキール語</summary>
        ba,
        /// <summary>ベラルーシ語</summary>
        be,
        /// <summary>ブルガリア語</summary>
        bg,
        /// <summary>ビハール語</summary>
        bh,
        /// <summary>ビスラマ語</summary>
        bi,
        /// <summary>バンバラ語</summary>
        bm,
        /// <summary>ベンガル語</summary>
        bn,
        /// <summary>チベット語</summary>
        bo,
        /// <summary>ブルトン語</summary>
        br,
        /// <summary>ボスニア語</summary>
        bs,
        /// <summary>カタロニア語</summary>
        ca,
        /// <summary>チェチェン語</summary>
        ce,
        /// <summary>チャモロ語</summary>
        ch,
        /// <summary>コルシカ語</summary>
        co,
        /// <summary>クリ語</summary>
        cr,
        /// <summary>チェコ語</summary>
        cs,
        /// <summary>教会スラブ語</summary>
        cu,
        /// <summary>チュヴァシュ語</summary>
        cv,
        /// <summary>ウェールズ語</summary>
        cy,
        /// <summary>デンマーク語</summary>
        da,
        /// <summary>ドイツ語</summary>
        de,
        /// <summary>ディベヒ語</summary>
        dv,
        /// <summary>ゾンカ語</summary>
        dz,
        /// <summary>エウェ語</summary>
        ee,
        /// <summary>ギリシャ語</summary>
        el,
        /// <summary>英語</summary>
        en,
        /// <summary>エスペラント</summary>
        eo,
        /// <summary>スペイン語</summary>
        es,
        /// <summary>エストニア語</summary>
        et,
        /// <summary>バスク語</summary>
        eu,
        /// <summary>ペルシア語</summary>
        fa,
        /// <summary>フラ語</summary>
        ff,
        /// <summary>フィンランド語</summary>
        fi,
        /// <summary>フィジー語</summary>
        fj,
        /// <summary>フェロー語</summary>
        fo,
        /// <summary>フランス語</summary>
        fr,
        /// <summary>西フリジア語</summary>
        fy,
        /// <summary>アイルランド語</summary>
        ga,
        /// <summary>スコットランド・ゲール語</summary>
        gd,
        /// <summary>ガリシア語</summary>
        gl,
        /// <summary>グアラニー語</summary>
        gn,
        /// <summary>グジャラート語</summary>
        gu,
        /// <summary>マン島語</summary>
        gv,
        /// <summary>ハウサ語</summary>
        ha,
        /// <summary>ヘブライ語</summary>
        he,
        /// <summary>ヒンディー語</summary>
        hi,
        /// <summary>ヒリ・モツ語</summary>
        ho,
        /// <summary>クロアチア語</summary>
        hr,
        /// <summary>ハイチ・クレオール語</summary>
        ht,
        /// <summary>ハンガリー語</summary>
        hu,
        /// <summary>アルメニア語</summary>
        hy,
        /// <summary>ヘレロ語</summary>
        hz,
        /// <summary>インターリングア</summary>
        ia,
        /// <summary>インドネシア語</summary>
        id,
        /// <summary>インターリング（インターリングエ）</summary>
        ie,
        /// <summary>イボ語</summary>
        ig,
        /// <summary>四川イ語</summary>
        ii,
        /// <summary>イヌピアック語</summary>
        ik,
        /// <summary>イド語</summary>
        io,
        /// <summary>アイスランド語</summary>
        @is,
        /// <summary>イタリア語</summary>
        it,
        /// <summary>イヌクトゥット語</summary>
        iu,
        /// <summary>日本語</summary>
        ja,
        /// <summary>ジャワ語</summary>
        jv,
        /// <summary>ジョージア語</summary>
        ka,
        /// <summary>コンゴ語</summary>
        kg,
        /// <summary>キクユ語</summary>
        ki,
        /// <summary>クワニャマ語</summary>
        kj,
        /// <summary>カザフ語</summary>
        kk,
        /// <summary>カラアリスート（グリーンランド語）</summary>
        kl,
        /// <summary>クメール語</summary>
        km,
        /// <summary>カンナダ語</summary>
        kn,
        /// <summary>韓国語</summary>
        ko,
        /// <summary>カヌリ語</summary>
        kr,
        /// <summary>カシミール語</summary>
        ks,
        /// <summary>クルド語</summary>
        ku,
        /// <summary>コミ語</summary>
        kv,
        /// <summary>コーンウォール語</summary>
        kw,
        /// <summary>キルギス語</summary>
        ky,
        /// <summary>ラテン語</summary>
        la,
        /// <summary>ルクセンブルク語</summary>
        lb,
        /// <summary>ガンダ語</summary>
        lg,
        /// <summary>リンブルフ語</summary>
        li,
        /// <summary>リンガラ語</summary>
        ln,
        /// <summary>ラオ語</summary>
        lo,
        /// <summary>リトアニア語</summary>
        lt,
        /// <summary>ルバ＝カタンガ語</summary>
        lu,
        /// <summary>ラトビア語</summary>
        lv,
        /// <summary>マダガスカル語</summary>
        mg,
        /// <summary>マーシャル語</summary>
        mh,
        /// <summary>マオリ語</summary>
        mi,
        /// <summary>北マケドニア語</summary>
        mk,
        /// <summary>マラヤーラム語</summary>
        ml,
        /// <summary>モンゴル語</summary>
        mn,
        /// <summary>マラーティー語</summary>
        mr,
        /// <summary>マレー語</summary>
        ms,
        /// <summary>マルタ語</summary>
        mt,
        /// <summary>ミャンマー語</summary>
        my,
        /// <summary>ナウル語</summary>
        na,
        /// <summary>ノルウェー語（ブークモール）</summary>
        nb,
        /// <summary>北ンデベレ語</summary>
        nd,
        /// <summary>ネパール語</summary>
        ne,
        /// <summary>ンドンガ語</summary>
        ng,
        /// <summary>オランダ語</summary>
        nl,
        /// <summary>ノルウェー語（ニーノシュク）</summary>
        nn,
        /// <summary>ノルウェー語</summary>
        no,
        /// <summary>南ンデベレ語</summary>
        nr,
        /// <summary>ナバホ語</summary>
        nv,
        /// <summary>ニャンジャ語</summary>
        ny,
        /// <summary>オック語（オクシタン）</summary>
        oc,
        /// <summary>オジブウェー語</summary>
        oj,
        /// <summary>オロモ語</summary>
        om,
        /// <summary>オリヤー語（オディア語）</summary>
        or,
        /// <summary>オセット語</summary>
        os,
        /// <summary>パンジャブ語</summary>
        pa,
        /// <summary>パーリ語</summary>
        pi,
        /// <summary>ポーランド語</summary>
        pl,
        /// <summary>パシュトー語</summary>
        ps,
        /// <summary>ポルトガル語</summary>
        pt,
        /// <summary>ケチュア語</summary>
        qu,
        /// <summary>ロマンシュ語</summary>
        rm,
        /// <summary>ルンディ語</summary>
        rn,
        /// <summary>ルーマニア語</summary>
        ro,
        /// <summary>ロシア語</summary>
        ru,
        /// <summary>ルワンダ語</summary>
        rw,
        /// <summary>サンスクリット語</summary>
        sa,
        /// <summary>サルデーニャ語</summary>
        sc,
        /// <summary>シンド語</summary>
        sd,
        /// <summary>北サーミ語</summary>
        se,
        /// <summary>サンゴ語</summary>
        sg,
        /// <summary>シンハラ語</summary>
        si,
        /// <summary>スロバキア語</summary>
        sk,
        /// <summary>スロベニア語</summary>
        sl,
        /// <summary>サモア語</summary>
        sm,
        /// <summary>ショナ語</summary>
        sn,
        /// <summary>ソマリ語</summary>
        so,
        /// <summary>アルバニア語</summary>
        sq,
        /// <summary>セルビア語</summary>
        sr,
        /// <summary>スワジ語</summary>
        ss,
        /// <summary>南ソト語</summary>
        st,
        /// <summary>スンダ語</summary>
        su,
        /// <summary>スウェーデン語</summary>
        sv,
        /// <summary>スワヒリ語</summary>
        sw,
        /// <summary>タミル語</summary>
        ta,
        /// <summary>テルグ語</summary>
        te,
        /// <summary>タジク語</summary>
        tg,
        /// <summary>タイ語</summary>
        th,
        /// <summary>ティグリニャ語</summary>
        ti,
        /// <summary>トルクメン語</summary>
        tk,
        /// <summary>タガログ語</summary>
        tl,
        /// <summary>ツワナ語</summary>
        tn,
        /// <summary>トンガ語</summary>
        to,
        /// <summary>トルコ語</summary>
        tr,
        /// <summary>ツォンガ語</summary>
        ts,
        /// <summary>タタール語</summary>
        tt,
        /// <summary>トウィ語</summary>
        tw,
        /// <summary>タヒチ語</summary>
        ty,
        /// <summary>ウイグル語</summary>
        ug,
        /// <summary>ウクライナ語</summary>
        uk,
        /// <summary>ウルドゥー語</summary>
        ur,
        /// <summary>ウズベク語</summary>
        uz,
        /// <summary>ヴェンダ語</summary>
        ve,
        /// <summary>ベトナム語</summary>
        vi,
        /// <summary>ヴォラピュク語</summary>
        vo,
        /// <summary>ワロン語</summary>
        wa,
        /// <summary>ウォロフ語</summary>
        wo,
        /// <summary>コサ語</summary>
        xh,
        /// <summary>イディッシュ語</summary>
        yi,
        /// <summary>ヨルバ語</summary>
        yo,
        /// <summary>チワン語</summary>
        za,
        /// <summary>中国語</summary>
        zh,
        /// <summary>中国語</summary>
        cn,
        /// <summary>ズールー語</summary>
        zu,
    }
}
