using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class PersonMapper
    {
        // エンティティ → DTO（サマリー）
        // PrimaryImageUrl はサービス層で設定するため、Mapperly のマッピング対象から除外する
        [MapperIgnoreTarget(nameof(PersonSummaryDto.PrimaryImageUrl))]
        public partial PersonSummaryDto ToSummaryDto(Person person);

        // エンティティ → DTO（詳細）
        // - Person.Images → PersonDetailDto.ImageUrls（全件）
        [MapProperty(nameof(Person.Images), nameof(PersonDetailDto.ImageUrls))]
        public partial PersonDetailDto ToDetailDto(Person person);

        // DTO → エンティティ（新規作成用）
        public partial Person ToEntity(PersonDetailDto dto);

        // DTO → エンティティ（更新用）
        // - PersonUpdateDto.ImageUrls → Person.Images
        // - PersonUpdateDto.ExternalIds → Person.ExternalIds
        [MapProperty(nameof(PersonUpdateDto.ImageUrls), nameof(Person.Images))]
        [MapProperty(nameof(PersonUpdateDto.ExternalIds), nameof(Person.ExternalIds))]
        public partial Person ToEntity(PersonUpdateDto dto);
        
        // DTO → エンティティ（新規作成用）
        // - PersonRegisterDto.ImageUrls → Person.Images
        // - PersonRegisterDto.ExternalIds → Person.ExternalIds
        [MapProperty(nameof(PersonRegisterDto.ImageUrls), nameof(Person.Images))]
        [MapProperty(nameof(PersonRegisterDto.ExternalIds), nameof(Person.ExternalIds))]
        public partial Person ToEntity(PersonRegisterDto dto);

        // DTO → エンティティ（既存エンティティ更新用）
        public partial void UpdateEntity(PersonDetailDto dto, Person entity);

        // RegisterImageDTO → Image 変換用
        public partial Image ToImage(RegisterImageDTO dto);

        // ExternalServiceIdRegisterDTO → ExternalServiceId 変換用
        public partial ExternalServiceId ToExternalServiceId(ExternalServiceIdRegisterDTO dto);
    }
}
