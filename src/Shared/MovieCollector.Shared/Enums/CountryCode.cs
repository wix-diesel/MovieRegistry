using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    /// <summary>
    /// 国コード（ISO 3166-1 alpha-2）
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CountryCode
    {
        /// <summary>アフガニスタン</summary>
        AF,
        /// <summary>オーランド諸島</summary>
        AX,
        /// <summary>アルバニア</summary>
        AL,
        /// <summary>
        /// オランダ領アンティル
        /// </summary>
        AN,
        /// <summary>アルジェリア</summary>
        DZ,
        /// <summary>アメリカ領サモア</summary>
        AS,
        /// <summary>アンドラ</summary>
        AD,
        /// <summary>アンゴラ</summary>
        AO,
        /// <summary>アンギラ</summary>
        AI,
        /// <summary>南極</summary>
        AQ,
        /// <summary>アンティグア・バーブーダ</summary>
        AG,
        /// <summary>アルゼンチン</summary>
        AR,
        /// <summary>アルメニア</summary>
        AM,
        /// <summary>アルバ</summary>
        AW,
        /// <summary>オーストラリア</summary>
        AU,
        /// <summary>オーストリア</summary>
        AT,
        /// <summary>アゼルバイジャン</summary>
        AZ,
        /// <summary>バハマ</summary>
        BS,
        /// <summary>バーレーン</summary>
        BH,
        /// <summary>バングラデシュ</summary>
        BD,
        /// <summary>バルバドス</summary>
        BB,
        /// <summary>ベラルーシ</summary>
        BY,
        /// <summary>ベルギー</summary>
        BE,
        /// <summary>ベリーズ</summary>
        BZ,
        /// <summary>ベナン</summary>
        BJ,
        /// <summary>バミューダ</summary>
        BM,
        /// <summary>ブータン</summary>
        BT,
        /// <summary>ボリビア</summary>
        BO,
        /// <summary>ボネール、シント・ユースタティウス及びサバ</summary>
        BQ,
        /// <summary>ボスニア・ヘルツェゴビナ</summary>
        BA,
        /// <summary>ボツワナ</summary>
        BW,
        /// <summary>ブーベ島</summary>
        BV,
        /// <summary>ブラジル</summary>
        BR,
        /// <summary>英領インド洋地域</summary>
        IO,
        /// <summary>ブルネイ・ダルサラーム</summary>
        BN,
        /// <summary>ブルガリア</summary>
        BG,
        /// <summary>ブルキナファソ</summary>
        BF,
        /// <summary>ブルンジ</summary>
        BI,
        /// <summary>カーボベルデ</summary>
        CV,
        /// <summary>カンボジア</summary>
        KH,
        /// <summary>カメルーン</summary>
        CM,
        /// <summary>カナダ</summary>
        CA,
        /// <summary>ケイマン諸島</summary>
        KY,
        /// <summary>中央アフリカ共和国</summary>
        CF,
        /// <summary>チャド</summary>
        TD,
        /// <summary>チリ</summary>
        CL,
        /// <summary>中華人民共和国</summary>
        CN,
        /// <summary>クリスマス島</summary>
        CX,
        /// <summary>ココス（キーリング）諸島</summary>
        CC,
        /// <summary>コロンビア</summary>
        CO,
        /// <summary>コモロ</summary>
        KM,
        /// <summary>コンゴ共和国</summary>
        CG,
        /// <summary>コンゴ民主共和国</summary>
        CD,
        /// <summary>クック諸島</summary>
        CK,
        /// <summary>コスタリカ</summary>
        CR,
        /// <summary>コートジボワール</summary>
        CI,
        /// <summary>クロアチア</summary>
        HR,
        /// <summary>キューバ</summary>
        CU,
        /// <summary>キュラソー</summary>
        CW,
        /// <summary>キプロス</summary>
        CY,
        /// <summary>チェコスロバキア</summary>
        CS,
        /// <summary>チェコ</summary>
        XC,
        /// <summary>チェコ</summary>
        CZ,
        /// <summary>デンマーク</summary>
        DK,
        /// <summary>ジブチ</summary>
        DJ,
        /// <summary>ドミニカ国</summary>
        DM,
        /// <summary>ドミニカ共和国</summary>
        DO,
        /// <summary>エクアドル</summary>
        EC,
        /// <summary>エジプト</summary>
        EG,
        /// <summary>エルサルバドル</summary>
        SV,
        /// <summary>赤道ギニア</summary>
        GQ,
        /// <summary>エリトリア</summary>
        ER,
        /// <summary>エストニア</summary>
        EE,
        /// <summary>エスワティニ</summary>
        SZ,
        /// <summary>エチオピア</summary>
        ET,
        /// <summary>フォークランド諸島</summary>
        FK,
        /// <summary>フェロー諸島</summary>
        FO,
        /// <summary>フィジー</summary>
        FJ,
        /// <summary>フィンランド</summary>
        FI,
        /// <summary>フランス</summary>
        FR,
        /// <summary>フランス領ギアナ</summary>
        GF,
        /// <summary>仏領ポリネシア</summary>
        PF,
        /// <summary>仏領南方・南極地域</summary>
        TF,
        /// <summary>ガボン</summary>
        GA,
        /// <summary>ガンビア</summary>
        GM,
        /// <summary>ジョージア</summary>
        GE,
        /// <summary>ドイツ</summary>
        DE,
        /// <summary>
        /// 東ドイツ
        /// </summary>
        XG,
        /// <summary>ガーナ</summary>
        GH,
        /// <summary>ジブラルタル</summary>
        GI,
        /// <summary>ギリシャ</summary>
        GR,
        /// <summary>グリーンランド</summary>
        GL,
        /// <summary>グレナダ</summary>
        GD,
        /// <summary>グアドループ</summary>
        GP,
        /// <summary>グアム</summary>
        GU,
        /// <summary>グアテマラ</summary>
        GT,
        /// <summary>ガーンジー</summary>
        GG,
        /// <summary>ギニア</summary>
        GN,
        /// <summary>ギニアビサウ</summary>
        GW,
        /// <summary>ガイアナ</summary>
        GY,
        /// <summary>ハイチ</summary>
        HT,
        /// <summary>ハード島とマクドナルド諸島</summary>
        HM,
        /// <summary>バチカン市国</summary>
        VA,
        /// <summary>ホンジュラス</summary>
        HN,
        /// <summary>香港</summary>
        HK,
        /// <summary>ハンガリー</summary>
        HU,
        /// <summary>アイスランド</summary>
        IS,
        /// <summary>インド</summary>
        IN,
        /// <summary>インドネシア</summary>
        ID,
        /// <summary>イラン</summary>
        IR,
        /// <summary>イラク</summary>
        IQ,
        /// <summary>アイルランド</summary>
        IE,
        /// <summary>マン島</summary>
        IM,
        /// <summary>イスラエル</summary>
        IL,
        /// <summary>イタリア</summary>
        IT,
        /// <summary>ジャマイカ</summary>
        JM,
        /// <summary>日本</summary>
        JP,
        /// <summary>ジャージー</summary>
        JE,
        /// <summary>ヨルダン</summary>
        JO,
        /// <summary>カザフスタン</summary>
        KZ,
        /// <summary>ケニア</summary>
        KE,
        /// <summary>キリバス</summary>
        KI,
        /// <summary>朝鮮民主主義人民共和国（北朝鮮）</summary>
        KP,
        /// <summary>大韓民国（韓国）</summary>
        KR,
        /// <summary>クウェート</summary>
        KW,
        /// <summary>キルギス</summary>
        KG,
        /// <summary>ラオス</summary>
        LA,
        /// <summary>ラトビア</summary>
        LV,
        /// <summary>レバノン</summary>
        LB,
        /// <summary>レソト</summary>
        LS,
        /// <summary>リベリア</summary>
        LR,
        /// <summary>リビア</summary>
        LY,
        /// <summary>リヒテンシュタイン</summary>
        LI,
        /// <summary>リトアニア</summary>
        LT,
        /// <summary>ルクセンブルク</summary>
        LU,
        /// <summary>マカオ</summary>
        MO,
        /// <summary>北マケドニア</summary>
        MK,
        /// <summary>マダガスカル</summary>
        MG,
        /// <summary>マラウイ</summary>
        MW,
        /// <summary>マレーシア</summary>
        MY,
        /// <summary>モルディブ</summary>
        MV,
        /// <summary>マリ</summary>
        ML,
        /// <summary>マルタ</summary>
        MT,
        /// <summary>マーシャル諸島</summary>
        MH,
        /// <summary>マルティニーク</summary>
        MQ,
        /// <summary>モーリタニア</summary>
        MR,
        /// <summary>モーリシャス</summary>
        MU,
        /// <summary>マヨット</summary>
        YT,
        /// <summary>メキシコ</summary>
        MX,
        /// <summary>ミクロネシア連邦</summary>
        FM,
        /// <summary>モルドバ</summary>
        MD,
        /// <summary>モナコ</summary>
        MC,
        /// <summary>モンゴル</summary>
        MN,
        /// <summary>モンテネグロ</summary>
        ME,
        /// <summary>モントセラト</summary>
        MS,
        /// <summary>モロッコ</summary>
        MA,
        /// <summary>モザンビーク</summary>
        MZ,
        /// <summary>ミャンマー</summary>
        MM,
        /// <summary>ナミビア</summary>
        NA,
        /// <summary>ナウル</summary>
        NR,
        /// <summary>ネパール</summary>
        NP,
        /// <summary>オランダ</summary>
        NL,
        /// <summary>ニューカレドニア</summary>
        NC,
        /// <summary>ニュージーランド</summary>
        NZ,
        /// <summary>ニカラグア</summary>
        NI,
        /// <summary>ニジェール</summary>
        NE,
        /// <summary>ナイジェリア</summary>
        NG,
        /// <summary>ニウエ</summary>
        NU,
        /// <summary>ノーフォーク島</summary>
        NF,
        /// <summary>北マリアナ諸島</summary>
        MP,
        /// <summary>ノルウェー</summary>
        NO,
        /// <summary>オマーン</summary>
        OM,
        /// <summary>パキスタン</summary>
        PK,
        /// <summary>パラオ</summary>
        PW,
        /// <summary>パレスチナ</summary>
        PS,
        /// <summary>パナマ</summary>
        PA,
        /// <summary>パプアニューギニア</summary>
        PG,
        /// <summary>パラグアイ</summary>
        PY,
        /// <summary>ペルー</summary>
        PE,
        /// <summary>フィリピン</summary>
        PH,
        /// <summary>ピトケアン諸島</summary>
        PN,
        /// <summary>ポーランド</summary>
        PL,
        /// <summary>ポルトガル</summary>
        PT,
        /// <summary>プエルトリコ</summary>
        PR,
        /// <summary>カタール</summary>
        QA,
        /// <summary>レユニオン</summary>
        RE,
        /// <summary>ルーマニア</summary>
        RO,
        /// <summary>ロシア</summary>
        RU,
        /// <summary>ソビエト連邦</summary>
        SU,
        /// <summary>ルワンダ</summary>
        RW,
        /// <summary>サン・バルテルミー</summary>
        BL,
        /// <summary>セントヘレナ、アセンション及びトリスタンダクーニャ</summary>
        SH,
        /// <summary>セントクリストファー・ネービス</summary>
        KN,
        /// <summary>セントルシア</summary>
        LC,
        /// <summary>サン・マルタン（フランス領）</summary>
        MF,
        /// <summary>サンピエール島・ミクロン島</summary>
        PM,
        /// <summary>セントビンセント及びグレナディーン諸島</summary>
        VC,
        /// <summary>サモア</summary>
        WS,
        /// <summary>サンマリノ</summary>
        SM,
        /// <summary>サントメ・プリンシペ</summary>
        ST,
        /// <summary>サウジアラビア</summary>
        SA,
        /// <summary>セネガル</summary>
        SN,
        /// <summary>セルビア</summary>
        RS,
        /// <summary>セーシェル</summary>
        SC,
        /// <summary>シエラレオネ</summary>
        SL,
        /// <summary>シンガポール</summary>
        SG,
        /// <summary>シント・マールテン（オランダ領）</summary>
        SX,
        /// <summary>スロバキア</summary>
        SK,
        /// <summary>スロベニア</summary>
        SI,
        /// <summary>ソロモン諸島</summary>
        SB,
        /// <summary>ソマリア</summary>
        SO,
        /// <summary>南アフリカ</summary>
        ZA,
        /// <summary>サウスジョージア・サウスサンドウィッチ諸島</summary>
        GS,
        /// <summary>南スーダン</summary>
        SS,
        /// <summary>スペイン</summary>
        ES,
        /// <summary>スリランカ</summary>
        LK,
        /// <summary>スーダン</summary>
        SD,
        /// <summary>スリナム</summary>
        SR,
        /// <summary>スバールバル・ヤンマイエン諸島</summary>
        SJ,
        /// <summary>スウェーデン</summary>
        SE,
        /// <summary>スイス</summary>
        CH,
        /// <summary>シリア</summary>
        SY,
        /// <summary>台湾</summary>
        TW,
        /// <summary>タジキスタン</summary>
        TJ,
        /// <summary>タンザニア</summary>
        TZ,
        /// <summary>タイ</summary>
        TH,
        /// <summary>東ティモール</summary>
        TL,
        /// <summary>トーゴ</summary>
        TG,
        /// <summary>トケラウ</summary>
        TK,
        /// <summary>トンガ</summary>
        TO,
        /// <summary>トリニダード・トバゴ</summary>
        TT,
        /// <summary>チュニジア</summary>
        TN,
        /// <summary>トルコ</summary>
        TR,
        /// <summary>トルクメニスタン</summary>
        TM,
        /// <summary>タークス・カイコス諸島</summary>
        TC,
        /// <summary>ツバル</summary>
        TV,
        /// <summary>ウガンダ</summary>
        UG,
        /// <summary>ウクライナ</summary>
        UA,
        /// <summary>アラブ首長国連邦</summary>
        AE,
        /// <summary>イギリス</summary>
        GB,
        /// <summary>アメリカ合衆国</summary>
        US,
        /// <summary>米領小離島</summary>
        UM,
        /// <summary>ウルグアイ</summary>
        UY,
        /// <summary>ウズベキスタン</summary>
        UZ,
        /// <summary>バヌアツ</summary>
        VU,
        /// <summary>ベネズエラ</summary>
        VE,
        /// <summary>ベトナム</summary>
        VN,
        /// <summary>英領ヴァージン諸島</summary>
        VG,
        /// <summary>米領ヴァージン諸島</summary>
        VI,
        /// <summary>ウォリス・フツナ</summary>
        WF,
        /// <summary>西サハラ</summary>
        EH,
        /// <summary>イエメン</summary>
        YE,
        /// <summary>
        /// ユーゴスラビア
        /// </summary>
        YU,
        /// <summary>ザンビア</summary>
        ZM,
        /// <summary>ジンバブエ</summary>
        ZW,
        /// <summary>北アイルランド</summary>
        XI
    }
}
