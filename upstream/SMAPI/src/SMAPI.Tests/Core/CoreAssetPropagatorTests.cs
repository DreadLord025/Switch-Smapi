using System;
using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Framework.Content;
using StardewModdingAPI.Metadata;
using StardewValley;

namespace SMAPI.Tests.Core;

/// <summary>Unit tests for <see cref="CoreAssetPropagator"/>.</summary>
[TestFixture]
internal class CoreAssetPropagatorTests
{
    /*********
    ** Unit tests
    *********/
    /****
    ** CanPropagateChanges
    ****/
    [Test(Description = "Assert that an unedited asset is skipped, and the current and localized asset names are checked for mod operations.")]
    public void CanPropagateChanges_UnmodifiedAsset_Skips()
    {
        // arrange
        IAssetName name = ParseName("Characters/Abigail");
        List<string> queried = [];

        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: name,
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) =>
            {
                queried.Add(assetName.Name);
                return false;
            }
        );

        // assert
        result.Should().BeFalse();
        queried.Should().Equal("Characters/Abigail", "Characters/Abigail.ru-RU", "Characters/Abigail_international");
    }

    [Test(Description = "Assert that an unedited asset in English only checks its own asset name, since localization isn't used.")]
    public void CanPropagateChanges_UnmodifiedAssetInEnglish_Skips()
    {
        // arrange
        IAssetName name = ParseName("Characters/Abigail");
        List<string> queried = [];

        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: name,
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.en,
            currentLocale: "en",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) =>
            {
                queried.Add(assetName.Name);
                return false;
            }
        );

        // assert
        result.Should().BeFalse();
        queried.Should().Equal("Characters/Abigail");
    }

    [Test(Description = "Assert that an asset which a mod currently loads/edits is propagated.")]
    public void CanPropagateChanges_CurrentModEdit_Propagates()
    {
        // arrange
        IAssetName name = ParseName("Characters/Abigail");

        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: name,
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) => assetName.Name == "Characters/Abigail"
        );

        // assert
        result.Should().BeTrue();
    }

    [Test(Description = "Assert that an asset which was loaded with mod edits is propagated even if the mod no longer edits it (so vanilla edits are restored).")]
    public void CanPropagateChanges_LoadedWithModEdit_Propagates()
    {
        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: ParseName("Data/Objects"),
            assetType: typeof(Dictionary<string, StardewValley.GameData.Objects.ObjectData>),
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: true,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (_, _) => false
        );

        // assert
        result.Should().BeTrue();
    }

    [Test(Description = "Assert that all assets are propagated when AssetReady handlers exist, since they can modify any cached asset in place.")]
    public void CanPropagateChanges_AssetReadyUsed_Propagates()
    {
        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: ParseName("Characters/Abigail"),
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: true,
            hasAssetRequestOperations: (_, _) => false
        );

        // assert
        result.Should().BeTrue();
    }

    [TestCase("Characters/Abigail.ru-RU", Description = "localized variant")]
    [TestCase("Characters/Abigail_international", Description = "'_international' variant")]
    public void CanPropagateChanges_LocalizedVariantEdit_Propagates(string editedName)
    {
        // act
        bool result = CoreAssetPropagator.CanPropagateChanges(
            assetName: ParseName("Characters/Abigail"),
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) => assetName.Name == editedName
        );

        // assert
        result.Should().BeTrue();
    }

    [Test(Description = "Assert that a localized asset name is only checked against its exact name (no duplicate locale suffix).")]
    public void CanPropagateChanges_LocalizedAssetName_ChecksExactNameOnly()
    {
        // arrange
        IAssetName name = ParseName("Maps/townInterior.ru-RU");
        List<string> queried = [];

        // act
        bool unedited = CoreAssetPropagator.CanPropagateChanges(
            assetName: name,
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) =>
            {
                queried.Add(assetName.Name);
                return false;
            }
        );
        bool edited = CoreAssetPropagator.CanPropagateChanges(
            assetName: name,
            assetType: DummyAssetType,
            currentLanguage: LocalizedContentManager.LanguageCode.ru,
            currentLocale: "ru-RU",
            wasLoadedWithModEdits: false,
            wasAssetReadyUsed: false,
            hasAssetRequestOperations: (assetName, _) => assetName.Name == "Maps/townInterior.ru-RU"
        );

        // assert
        unedited.Should().BeFalse();
        edited.Should().BeTrue();
        queried.Should().Equal("Maps/townInterior.ru-RU");
    }

    [Test(Description = "Assert that a mod which only provides its own virtual assets (like NPC Map Locations) doesn't cause core assets to be propagated.")]
    public void CanPropagateChanges_ModOnlyEditsOwnAssets_SkipsCoreAssets()
    {
        // arrange
        bool HasOps(IAssetName assetName, Type _) => assetName.Name.StartsWith("Mods/Bouhm.NPCMapLocations/", StringComparison.OrdinalIgnoreCase);

        // act
        bool coreTexture = CoreAssetPropagator.CanPropagateChanges(ParseName("Characters/Abigail"), DummyAssetType, LocalizedContentManager.LanguageCode.ru, "ru-RU", false, false, HasOps);
        bool coreData = CoreAssetPropagator.CanPropagateChanges(ParseName("Data/Objects"), DummyAssetType, LocalizedContentManager.LanguageCode.ru, "ru-RU", false, false, HasOps);
        bool modAsset = CoreAssetPropagator.CanPropagateChanges(ParseName("Mods/Bouhm.NPCMapLocations/NPCs.ru-RU"), DummyAssetType, LocalizedContentManager.LanguageCode.ru, "ru-RU", false, false, HasOps);

        // assert
        coreTexture.Should().BeFalse();
        coreData.Should().BeFalse();
        modAsset.Should().BeTrue();
    }


    /*********
    ** Private methods
    *********/
    /// <summary>A stand-in asset type passed to <see cref="CoreAssetPropagator.CanPropagateChanges"/> (the decision logic is type-agnostic).</summary>
    private static readonly Type DummyAssetType = typeof(Dictionary<string, object>);

    /// <summary>Parse an asset name for tests.</summary>
    /// <param name="rawName">The asset name to parse.</param>
    private static IAssetName ParseName(string rawName)
    {
        return AssetName.Parse(rawName, parseLocale: locale => locale switch
        {
            "ru-RU" => LocalizedContentManager.LanguageCode.ru,
            _ => null
        });
    }
}
