using commonItems;
using commonItems.Exceptions;
using commonItems.Mods;
using ImageMagick;
using ImperatorToCK3.CommonUtils.Genes;
using ImperatorToCK3.Imperator.Characters;
using ImperatorToCK3.Mappers.Gene;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace ImperatorToCK3.CK3.Characters;

internal sealed class DNAFactory {
	private readonly IPixelCollection<ushort> irHairPalettePixels;
	private readonly IPixelCollection<ushort> irSkinPalettePixels;
	private readonly IPixelCollection<ushort> irEyePalettePixels;

	private readonly ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3HairColorToPaletteCoordinatesDict = new();
	private readonly ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3SkinColorToPaletteCoordinatesDict = new();
	private readonly ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3EyeColorToPaletteCoordinatesDict = new();
	private readonly ConcurrentDictionary<(ushort X, ushort Y), DNA.PaletteCoordinates> hairPaletteCoordinatesCache = new();
	private readonly ConcurrentDictionary<(ushort X, ushort Y), DNA.PaletteCoordinates> skinPaletteCoordinatesCache = new();
	private readonly ConcurrentDictionary<(ushort X, ushort Y), DNA.PaletteCoordinates> eyePaletteCoordinatesCache = new();
	private readonly object irHairPaletteLock = new();
	private readonly object irSkinPaletteLock = new();
	private readonly object irEyePaletteLock = new();
	private readonly Dictionary<string, string[]> validCK3TemplateIdsByGeneId = [];

	// Gene definitions and their middle templates depend only on the loaded CK3 genes, never on the
	// character, so they are computed once in the constructor instead of per character.
	private readonly Dictionary<string, MorphGene> morphGenesById = new(StringComparer.Ordinal);
	private readonly Dictionary<string, string> middleMorphTemplateByGeneId = new(StringComparer.Ordinal);
	private readonly Dictionary<string, HashSet<string>> morphTemplateIdsByGeneId = new(StringComparer.Ordinal);
	private readonly Dictionary<string, Dictionary<string, AccessoryGeneTemplate>> accessoryTemplatesByIdByGeneId = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<(string GeneId, string AgeSex, string ObjectName), AccessoryGeneTemplate?> smallestAccessoryTemplatesByObject = new();
	private readonly ConcurrentDictionary<(string GeneId, string AgeSex, string ObjectName), AccessoryGeneTemplate?> firstAccessoryTemplatesByObject = new();
	private readonly Dictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> accessoryMiddleValueByGeneAndAgeSex = [];
	private MorphGene[] ck3MorphGenes = [];
	private AccessoryGene[] ck3AccessoryGenes = [];
	private string[] ageMorphTemplateIds = [];

	// Morph genes that have a direct equivalent in Imperator, in the order they are converted in.
	private static readonly string[] irMorphGenesWithDirectEquivalents = [
		"gene_head_height", "gene_head_width", "gene_head_profile",
		"gene_head_top_height", "gene_head_top_width",
		"gene_forehead_height", "gene_forehead_width", "gene_forehead_angle", "gene_forehead_roundness",
		"gene_forehead_brow_height",
		"gene_neck_length", "gene_neck_width",
		"gene_chin_forward", "gene_chin_height", "gene_chin_width",
		"gene_eye_distance", "gene_eye_height", "gene_eye_angle", "gene_eye_depth", "gene_eye_shut",
		"gene_mouth_width", "gene_mouth_forward", "gene_mouth_height",
		"gene_mouth_corner_height", "gene_mouth_corner_depth",
		"gene_mouth_lower_lip_size", "gene_mouth_upper_lip_size",
		"gene_jaw_forward", "gene_jaw_angle", "gene_jaw_height", "gene_jaw_width",
		"gene_bs_jaw_def",
		"complexion"
	];

	private readonly GenesDB ck3GenesDB;
	private readonly AccessoryGeneMapper accessoryGeneMapper = new("configurables/accessory_genes_map.txt");
	private readonly MorphGeneTemplateMapper morphGeneTemplateMapper = new("configurables/morph_gene_templates_map.txt");

	internal DNAFactory(ModFilesystem irModFS, ModFilesystem ck3ModFS) {
		Logger.Debug("Reading color palettes...");

		var ck3HairPalettePath = ck3ModFS.GetActualFileLocation("gfx/portraits/hair_palette.dds") ??
		                         throw new ConverterException("Could not find CK3 hair palette!");
		var ck3HairPalettePixels = new MagickImage(ck3HairPalettePath).GetPixels();
		var irHairPalettePath = irModFS.GetActualFileLocation("gfx/portraits/hair_palette.dds");
		if (irHairPalettePath is null) {
			Logger.Warn("Could not find Imperator hair palette, using CK3 palette as fallback!");
			irHairPalettePixels = ck3HairPalettePixels;
		} else {
			irHairPalettePixels = new MagickImage(irHairPalettePath).GetPixels();
		}

		var ck3SkinPalettePath = ck3ModFS.GetActualFileLocation("gfx/portraits/skin_palette.dds") ??
		                         throw new ConverterException("Could not find CK3 skin palette!");
		var ck3SkinPalettePixels = new MagickImage(ck3SkinPalettePath).GetPixels();
		var irSkinPalettePath = irModFS.GetActualFileLocation("gfx/portraits/skin_palette.dds");
		if (irSkinPalettePath is null) {
			Logger.Warn("Could not find Imperator skin palette, using CK3 palette as fallback!");
			irSkinPalettePixels = ck3SkinPalettePixels;
		} else {
			irSkinPalettePixels = new MagickImage(irSkinPalettePath).GetPixels();
		}

		var ck3EyePalettePath = ck3ModFS.GetActualFileLocation("gfx/portraits/eye_palette.dds") ??
		                        throw new ConverterException("Could not find CK3 eye palette!");
		var ck3EyePalettePixels = new MagickImage(ck3EyePalettePath).GetPixels();
		var irEyePalettePath = irModFS.GetActualFileLocation("gfx/portraits/eye_palette.dds");
		if (irEyePalettePath is null) {
			Logger.Warn("Could not find Imperator eye palette, using CK3 palette as fallback!");
			irEyePalettePixels = ck3EyePalettePixels;
		} else {
			irEyePalettePixels = new MagickImage(irEyePalettePath).GetPixels();
		}

		Logger.Debug("Initializing genes database...");
		ck3GenesDB = new GenesDB(ck3ModFS);
		CacheValidCK3TemplateIdsByGene();
		CacheGeneMiddleValues();

		Logger.Debug("Building color conversion caches...");
		BuildColorConversionCaches(ck3HairPalettePixels, ck3SkinPalettePixels, ck3EyePalettePixels);
	}

	private void CacheValidCK3TemplateIdsByGene() {
		foreach (var gene in ck3GenesDB.AccessoryGenes) {
			validCK3TemplateIdsByGeneId[gene.Id] = [.. gene.GeneTemplates.Select(template => template.Id)];
			accessoryTemplatesByIdByGeneId[gene.Id] = CacheAccessoryTemplatesById(gene);
		}

		foreach (var gene in ck3GenesDB.SpecialAccessoryGenes) {
			validCK3TemplateIdsByGeneId[gene.Id] = [.. gene.GeneTemplates.Select(template => template.Id)];
			accessoryTemplatesByIdByGeneId[gene.Id] = CacheAccessoryTemplatesById(gene);
		}
	}

	private static Dictionary<string, AccessoryGeneTemplate> CacheAccessoryTemplatesById(AccessoryGene gene) {
		var templatesById = new Dictionary<string, AccessoryGeneTemplate>(StringComparer.Ordinal);
		foreach (var template in gene.GeneTemplates) {
			templatesById[template.Id] = template;
		}
		return templatesById;
	}

	/// <summary>
	/// Caches gene lookups and the middle template of every gene. These depend only on the CK3
	/// gene definitions, so computing them once here keeps them out of the per-character path.
	/// </summary>
	private void CacheGeneMiddleValues() {
		ck3MorphGenes = [.. ck3GenesDB.MorphGenes];
		foreach (var gene in ck3MorphGenes) {
			morphGenesById[gene.Id] = gene;
			morphTemplateIdsByGeneId[gene.Id] = [.. gene.GeneTemplates.Select(template => template.Id)];
			try {
				middleMorphTemplateByGeneId[gene.Id] = ComputeMiddleMorphTemplateName(gene);
			} catch (ArgumentOutOfRangeException) {
				// A gene without templates cannot get a middle template. The per-character path
				// recomputes it and reports the failure for that character only, as it did before.
			}
		}
		if (morphGenesById.TryGetValue("gene_age", out var ageGene)) {
			ageMorphTemplateIds = ComputeAgeMorphTemplateIds(ageGene);
		}

		ck3AccessoryGenes = [.. ck3GenesDB.AccessoryGenes];
		foreach (var gene in ck3AccessoryGenes) {
			foreach (var (ageSex, middleValue) in ComputeAccessoryMiddleValues(gene)) {
				accessoryMiddleValueByGeneAndAgeSex[(gene.Id, ageSex)] = middleValue;
			}
		}
	}

	private static string[] ComputeAgeMorphTemplateIds(MorphGene ageGene) {
		return ageGene.GeneTemplates
			.Where(t => t.Id is not ("old_beauty_1" or "no_aging"))
			.Select(t => t.Id)
			.ToArray();
	}

	/// <summary>
	/// Computes, for every age/sex the gene has a weight block for, the middle template and the
	/// object the gene uses by default. Depends only on the gene, never on the character.
	/// </summary>
	private static Dictionary<string, (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> ComputeAccessoryMiddleValues(AccessoryGene gene) {
		var middleValuesByAgeSex = new Dictionary<string, (string, WeightBlock, string?)>(StringComparer.Ordinal);
		if (gene.GeneTemplates.Count == 0) {
			// Reported per character by the caller, as it was before this cache existed.
			return middleValuesByAgeSex;
		}

		var middleTemplate = ComputeMiddleAccessoryTemplate(gene);
		foreach (var (ageSex, weightBlock) in middleTemplate.AgeSexWeightBlocks) {
			middleValuesByAgeSex[ageSex] = (
				middleTemplate.Id,
				weightBlock,
				weightBlock.GetMatchingObject(0.5)
			);
		}

		return middleValuesByAgeSex;
	}

	private static AccessoryGeneTemplate ComputeMiddleAccessoryTemplate(AccessoryGene gene) {
		var geneTemplates = gene.GeneTemplates
			.OrderBy(t => t.Index)
			.ToImmutableList();
		return geneTemplates[geneTemplates.Count / 2];
	}

	private static string ComputeMiddleMorphTemplateName(MorphGene gene) {
		var geneTemplates = gene.GeneTemplates
			.OrderBy(t => t.Index)
			.ToImmutableList();
		var visibleGeneTemplates = geneTemplates
			.Where(t => t.Visible)
			.ToImmutableList();
		var geneTemplatesToUse = visibleGeneTemplates.Count > 0 ? visibleGeneTemplates : geneTemplates;
		return geneTemplatesToUse[geneTemplatesToUse.Count / 2].Id;
	}

	internal DNA GenerateDNA(Imperator.Characters.Character irCharacter, PortraitData irPortraitData) {
		return GenerateDNA(irCharacter, irPortraitData, PrecomputeColorDNA(irPortraitData));
	}

	/// <summary>
	/// Converts the color genes and applies eye-color overrides. This has to run in character order,
	/// because the closest-color cache is populated on demand and its contents affect later lookups.
	/// </summary>
	internal Dictionary<string, DNAColorGeneValue> PrecomputeColorDNA(PortraitData irPortraitData) {
		var colorDNAValues = new Dictionary<string, DNAColorGeneValue>(3);
		ConvertColorGenes(irPortraitData, colorDNAValues);
		if (irPortraitData.AccessoryGenesDict["eye_accessory"].GeneTemplate == "red_eyes") {
			SetRedEyes(colorDNAValues, ck3EyeColorToPaletteCoordinatesDict);
		}
		return colorDNAValues;
	}

	internal DNA GenerateDNA(
		Imperator.Characters.Character irCharacter,
		PortraitData irPortraitData,
		Dictionary<string, DNAColorGeneValue> colorDNAValues
	) {
		var id = $"dna_{irCharacter.Id}";

		// Convert some accessory genes.
		var accessoryDNAValues = new Dictionary<string, DNAAccessoryGeneValue>(ck3AccessoryGenes.Length + 4);
		ConvertBeard(irCharacter, irPortraitData, accessoryDNAValues);
		ConvertHairstyle(irCharacter, irPortraitData, accessoryDNAValues);
		ConvertClothes(irCharacter, irPortraitData, accessoryDNAValues);
		ConvertEyeAccessories(irCharacter, irPortraitData, colorDNAValues, accessoryDNAValues, ck3GenesDB, ck3EyeColorToPaletteCoordinatesDict);

		var morphDNAValues = new Dictionary<string, DNAGeneValue>(ck3MorphGenes.Length + 2);
		ConvertMorphGenesWithDirectEquivalents(irPortraitData, morphDNAValues);

		morphDNAValues.Add("gene_age", GetAgeGeneValue(irCharacter));

		ConvertBaldness(irCharacter, morphDNAValues, accessoryDNAValues);

		SetNormalTeeth(irCharacter, accessoryDNAValues);

		UseMiddleValuesForRemainingGenes(irCharacter, accessoryDNAValues, morphDNAValues);

		return new DNA(id, colorDNAValues, morphDNAValues, accessoryDNAValues);
	}

	private void UseMiddleValuesForRemainingGenes(Imperator.Characters.Character irCharacter, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues, Dictionary<string, DNAGeneValue> morphDNAValues) {
		// Use middle values for the rest of the genes.
		foreach (var gene in ck3MorphGenes) {
			if (morphDNAValues.ContainsKey(gene.Id)) {
				continue;
			}
			if (!middleMorphTemplateByGeneId.TryGetValue(gene.Id, out var templateName)) {
				// Only reachable for a gene without templates; recompute so the failure is reported
				// for this character alone, as before the cache existed.
				templateName = ComputeMiddleMorphTemplateName(gene);
			}
			morphDNAValues.Add(gene.Id, new DNAGeneValue {
				TemplateName = templateName,
				IntSliderValue = 128,
				TemplateRecessiveName = templateName,
				IntSliderValueRecessive = 128
			});
		}

		foreach (var gene in ck3AccessoryGenes) {
			if (accessoryDNAValues.ContainsKey(gene.Id)) {
				continue;
			}
			ApplyMiddleAccessoryValue(gene, irCharacter.AgeSex, accessoryMiddleValueByGeneAndAgeSex, accessoryDNAValues);
		}
	}

	/// <summary>
	/// Fills in the middle template and default object for accessory genes that the character has no
	/// value for yet.
	/// </summary>
	private static void ApplyMiddleAccessoryValues(
		IEnumerable<AccessoryGene> missingAccessoryGenes,
		string ageSex,
		IReadOnlyDictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> precomputedMiddleValues,
		Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		foreach (var gene in missingAccessoryGenes) {
			ApplyMiddleAccessoryValue(gene, ageSex, precomputedMiddleValues, accessoryDNAValues);
		}
	}

	private static void ApplyMiddleAccessoryValue(
		AccessoryGene gene,
		string ageSex,
		IReadOnlyDictionary<(string GeneId, string AgeSex), (string TemplateId, WeightBlock WeightBlock, string? ObjectName)> precomputedMiddleValues,
		Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		if (!precomputedMiddleValues.TryGetValue((gene.Id, ageSex), out var middleValue)) {
			if (gene.GeneTemplates.Count == 0) {
				// A gene without templates has no middle template. Recompute it so the failure is
				// reported for this character alone, as it was before the cache existed.
				ComputeMiddleAccessoryTemplate(gene);
			}
			// Otherwise no template has a weight block for this age/sex, so the gene is skipped.
			return;
		}

		if (middleValue.ObjectName is not null) {
			accessoryDNAValues[gene.Id] = new(middleValue.TemplateId, middleValue.ObjectName, middleValue.WeightBlock);
		} else {
			Logger.Warn($"Failed to find middle object for gene {gene.Id}!");
		}
	}

	private void ConvertColorGenes(PortraitData irPortraitData, Dictionary<string, DNAColorGeneValue> colorDNAValues) {
		// Convert colors. Palettes are 512x512, but we need a 0-255 value, so we divide the coordinates by 2.
		var hairCoordinates = GetCachedPaletteCoordinates(
			irPortraitData.HairColorPaletteCoordinates, irHairPalettePixels, ck3HairColorToPaletteCoordinatesDict,
			hairPaletteCoordinatesCache, irHairPaletteLock
		);
		var hairCoordinates2 = GetCachedPaletteCoordinates(
			irPortraitData.HairColor2PaletteCoordinates, irHairPalettePixels, ck3HairColorToPaletteCoordinatesDict,
			hairPaletteCoordinatesCache, irHairPaletteLock
		);
		colorDNAValues.Add("hair_color", new DNAColorGeneValue {
			X = (byte)(hairCoordinates.X / 2),
			Y = (byte)(hairCoordinates.Y / 2),
			XRecessive = (byte)(hairCoordinates2.X / 2),
			YRecessive = (byte)(hairCoordinates2.Y / 2)
		});

		var skinCoordinates = GetCachedPaletteCoordinates(
			irPortraitData.SkinColorPaletteCoordinates, irSkinPalettePixels, ck3SkinColorToPaletteCoordinatesDict,
			skinPaletteCoordinatesCache, irSkinPaletteLock
		);
		var skinCoordinates2 = GetCachedPaletteCoordinates(
			irPortraitData.SkinColor2PaletteCoordinates, irSkinPalettePixels, ck3SkinColorToPaletteCoordinatesDict,
			skinPaletteCoordinatesCache, irSkinPaletteLock
		);
		colorDNAValues.Add("skin_color", new DNAColorGeneValue {
			X = (byte)(skinCoordinates.X / 2),
			Y = (byte)(skinCoordinates.Y / 2),
			XRecessive = (byte)(skinCoordinates2.X / 2),
			YRecessive = (byte)(skinCoordinates2.Y / 2)
		});

		var eyeCoordinates = GetCachedPaletteCoordinates(
			irPortraitData.EyeColorPaletteCoordinates, irEyePalettePixels, ck3EyeColorToPaletteCoordinatesDict,
			eyePaletteCoordinatesCache, irEyePaletteLock
		);
		var eyeCoordinates2 = GetCachedPaletteCoordinates(
			irPortraitData.EyeColor2PaletteCoordinates, irEyePalettePixels, ck3EyeColorToPaletteCoordinatesDict,
			eyePaletteCoordinatesCache, irEyePaletteLock
		);
		colorDNAValues.Add("eye_color", new DNAColorGeneValue {
			X = (byte)(eyeCoordinates.X / 2),
			Y = (byte)(eyeCoordinates.Y / 2),
			XRecessive = (byte)(eyeCoordinates2.X / 2),
			YRecessive = (byte)(eyeCoordinates2.Y / 2)
		});
	}

	private void SetNormalTeeth(Imperator.Characters.Character irCharacter, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		// Use normal teeth for everyone. I:R doesn't have characters with no teeth.
		var teethGeneTemplate = ck3GenesDB.AccessoryGenes["teeth_accessory"].GeneTemplates["normal_teeth"];
		if (teethGeneTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? teethWeightBlock)) {
			accessoryDNAValues["teeth_accessory"] = new DNAAccessoryGeneValue(
				teethGeneTemplate.Id,
				teethWeightBlock.GetMatchingObject(0.5) ?? teethWeightBlock.ObjectNames.First(),
				teethWeightBlock
			);
		}
	}

	private void ConvertMorphGenesWithDirectEquivalents(PortraitData irPortraitData, Dictionary<string, DNAGeneValue> morphDNAValues) {
		foreach (var geneName in irMorphGenesWithDirectEquivalents) {
			var irGeneData = irPortraitData.MorphGenesDict[geneName];
			if (!morphGenesById.TryGetValue(geneName, out var ck3Gene)) {
				throw new InvalidOperationException($"Could not find CK3 morph gene {geneName}!");
			}

			var ck3TemplateName = morphGeneTemplateMapper.GetCK3Template(geneName, irGeneData.TemplateName);
			var ck3TemplateIds = morphTemplateIdsByGeneId[ck3Gene.Id];
			if (ck3TemplateName is null || !ck3TemplateIds.Contains(ck3TemplateName)) {
				Logger.Warn($"Could not find template {ck3TemplateName} for gene {geneName} in CK3!");
				continue;
			}

			var ck3GeneTemplateRecessiveName = morphGeneTemplateMapper.GetCK3Template(geneName, irGeneData.TemplateRecessiveName);
			if (ck3GeneTemplateRecessiveName is null || !ck3TemplateIds.Contains(ck3GeneTemplateRecessiveName)) {
				Logger.Warn($"Could not find template {ck3GeneTemplateRecessiveName} for gene {geneName} in CK3!");
				continue;
			}

			morphDNAValues.Add(geneName, new DNAGeneValue {
				TemplateName = ck3TemplateName!,
				IntSliderValue = irGeneData.Value,
				TemplateRecessiveName = ck3GeneTemplateRecessiveName!,
				IntSliderValueRecessive = irGeneData.ValueRecessive
			});
		}
	}

	private void ConvertClothes(Imperator.Characters.Character irCharacter, PortraitData irPortraitData, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		if (ck3GenesDB.SpecialAccessoryGenes.TryGetValue("clothes", out var ck3ClothesGene)) {
			var clothesGeneValue = MatchAccessoryGeneValueByTemplate(irCharacter, irPortraitData, "clothes", ck3ClothesGene);
			if (clothesGeneValue is not null) {
				accessoryDNAValues.Add(ck3ClothesGene.Id, clothesGeneValue.Value);
			}
		} else {
			Logger.Warn("clothes not found in CK3 special accessory genes!");
		}
	}

	private void ConvertBeard(Imperator.Characters.Character irCharacter, PortraitData irPortraitData, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		if (ck3GenesDB.SpecialAccessoryGenes.TryGetValue("beards", out var beardGene)) {
			var beardGeneValue = MatchAccessoryGeneValueByObject(
				irCharacter,
				irPortraitData,
				"beards",
				beardGene
			);
			if (beardGeneValue is not null) {
				accessoryDNAValues.Add("beards", beardGeneValue.Value);
			}
		} else {
			Logger.Warn("beards not found in CK3 special accessory genes!");
		}
	}

	private void ConvertHairstyle(Imperator.Characters.Character irCharacter, PortraitData irPortraitData, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		if (ck3GenesDB.SpecialAccessoryGenes.TryGetValue("hairstyles", out var hairstylesGene)) {
			var hairstylesGeneValue = MatchAccessoryGeneValueByObject(
				irCharacter,
				irPortraitData,
				"hairstyles",
				hairstylesGene
			);
			if (hairstylesGeneValue is not null) {
				accessoryDNAValues.Add("hairstyles", hairstylesGeneValue.Value);
			}
		} else {
			Logger.Warn("hairstyles not found in CK3 special accessory genes!");
		}
	}

	private void ConvertBaldness(Imperator.Characters.Character irCharacter, Dictionary<string, DNAGeneValue> morphDNAValues, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues) {
		if (irCharacter.IsBald) {
			morphDNAValues["gene_baldness"] = new DNAGeneValue {
				TemplateName = "male_pattern_baldness",
				IntSliderValue = 127,
				TemplateRecessiveName = "male_pattern_baldness",
				IntSliderValueRecessive = 127
			};

			if (ck3GenesDB.SpecialAccessoryGenes.TryGetValue("hairstyles", out var hairstylesGene)) {
				DNAAccessoryGeneValue? hairstylesGeneValue = null;

				// If m_hair_fp4_indian_01_full_bald (which is close to I:R baldness) exists, use it.
				const string indianBaldnessObjectName = "m_hair_fp4_indian_01_full_bald";
				if (hairstylesGene.GeneTemplates.TryGetValue("fp4_bald_hairstyles", out var ck3GeneTemplate)) {
					if (ck3GeneTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? weightBlock) && weightBlock.ContainsObject(indianBaldnessObjectName)) {
						hairstylesGeneValue = new DNAAccessoryGeneValue(ck3GeneTemplate.Id, indianBaldnessObjectName, weightBlock);
					}
				}

				// Otherwise, just use the no_hairstyles template.
				const string baldnessObjectName = "bald";
				if (hairstylesGeneValue is null && hairstylesGene.GeneTemplates.TryGetValue("no_hairstyles", out var noHairStylesTemplate)) {
					if (noHairStylesTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? weightBlock) && weightBlock.ContainsObject(baldnessObjectName)) {
						hairstylesGeneValue = new DNAAccessoryGeneValue(noHairStylesTemplate.Id, baldnessObjectName, weightBlock);
					}
				}

				if (hairstylesGeneValue.HasValue) {
					accessoryDNAValues["hairstyles"] = hairstylesGeneValue.Value;
				}
			}

			morphDNAValues["gene_balding_hair_effect"] = new DNAGeneValue {
				TemplateName = "baldness_stage_2",
				IntSliderValue = 255,
				TemplateRecessiveName = "baldness_stage_2",
				IntSliderValueRecessive = 255
			};
		} else {
			morphDNAValues["gene_baldness"] = new DNAGeneValue {
				TemplateName = "no_baldness",
				IntSliderValue = 127,
				TemplateRecessiveName = "no_baldness",
				IntSliderValueRecessive = 127
			};
		}
	}

	/// <summary>
	/// Returns CK3 gene value string after object-to-object matching
	/// (for example I:R male_beard_1 to CK3 male_beard_western_03).
	/// </summary>
	private DNAAccessoryGeneValue? MatchAccessoryGeneValueByObject(
		Imperator.Characters.Character irCharacter,
		PortraitData irPortraitData,
		string irGeneName,
		AccessoryGene ck3Gene
	) {
		if (!irPortraitData.AccessoryGenesDict.TryGetValue(irGeneName, out var geneInfo)) {
			return null;
		}

		var convertedSetEntry = accessoryGeneMapper.GetObjectFromObject(irGeneName, geneInfo.ObjectName);
		if (convertedSetEntry is null) {
			Logger.Warn($"No object mappings found for {geneInfo.ObjectName} in gene {irGeneName}!");
			return null;
		}

		// Prefer using the smallest template that contains the object.
		var ageSex = irCharacter.AgeSex;
		var ck3GeneTemplate = smallestAccessoryTemplatesByObject.GetOrAdd(
			(ck3Gene.Id, ageSex, convertedSetEntry),
			_ => ck3Gene.GeneTemplates
				.OrderBy(t => t.ObjectCountForAgeSex(ageSex))
				.FirstOrDefault(t => t.ContainsObjectForAgeSex(ageSex, convertedSetEntry))
		);
		if (ck3GeneTemplate is null) {
			Logger.Warn($"No template found for {convertedSetEntry} in CK3 gene {ck3Gene.Id}!");
			return null;
		}
		var convertedSetEntryRecessive = accessoryGeneMapper.GetObjectFromObject(irGeneName, geneInfo.ObjectNameRecessive);
		if (convertedSetEntryRecessive is null) {
			Logger.Warn($"No object mappings found for {geneInfo.ObjectNameRecessive} in gene {irGeneName}!");
			return null;
		}
		var ck3GeneTemplateRecessive = firstAccessoryTemplatesByObject.GetOrAdd(
			(ck3Gene.Id, ageSex, convertedSetEntryRecessive),
			_ => ck3Gene.GeneTemplates
				.FirstOrDefault(t => t.ContainsObjectForAgeSex(ageSex, convertedSetEntryRecessive))
		);
		if (ck3GeneTemplateRecessive is null) {
			Logger.Warn($"No template found for {convertedSetEntryRecessive} in CK3 gene {ck3Gene.Id}!");
			return null;
		}

		return new DNAAccessoryGeneValue(ck3GeneTemplate.Id, convertedSetEntry, ck3GeneTemplate.AgeSexWeightBlocks[irCharacter.AgeSex], ck3GeneTemplateRecessive.Id, convertedSetEntryRecessive, ck3GeneTemplateRecessive.AgeSexWeightBlocks[irCharacter.AgeSex]);
	}

	/// <summary>
	/// Returns CK3 gene value string after template-to-template matching
	/// (for example I:R roman_clothes to CK3 byzantine_low_nobility_clothes).
	/// </summary>
	private DNAAccessoryGeneValue? MatchAccessoryGeneValueByTemplate(
		Imperator.Characters.Character irCharacter,
		PortraitData irPortraitData,
		string imperatorGeneName,
		AccessoryGene ck3Gene
	) {
		if (!irPortraitData.AccessoryGenesDict.TryGetValue(imperatorGeneName, out var geneInfo)) {
			return null;
		}

		string[] validCK3TemplateIds = validCK3TemplateIdsByGeneId[ck3Gene.Id];

		var ck3GeneTemplateName = accessoryGeneMapper.GetTemplateFromTemplate(imperatorGeneName, geneInfo.GeneTemplate, validCK3TemplateIds);
		if (ck3GeneTemplateName is null) {
			Logger.Warn($"No template-to-template mapping found for gene {imperatorGeneName} and template {geneInfo.GeneTemplate}!");
			// Try to return first found template as a fallback.
			var fallbackTemplateName = accessoryGeneMapper.GetFallbackTemplateForGene(imperatorGeneName, validCK3TemplateIds);
			if (fallbackTemplateName is not null) {
				ck3GeneTemplateName = fallbackTemplateName;
			} else {
				return null;
			}
		}
		var ck3GeneTemplateNameRecessive = accessoryGeneMapper.GetTemplateFromTemplate(imperatorGeneName, geneInfo.GeneTemplateRecessive, validCK3TemplateIds);
		if (ck3GeneTemplateNameRecessive is null) {
			Logger.Warn($"No template-to-template mapping found for gene {imperatorGeneName} and recessive template {geneInfo.GeneTemplateRecessive}!");
			// Use dominant template as a fallback.
			ck3GeneTemplateNameRecessive = ck3GeneTemplateName;
		}
		double percentage = (irCharacter.Id % 100) / 100.0;

		var ck3GeneTemplate = GetAccessoryTemplateById(ck3Gene, ck3GeneTemplateName);
		var ck3WeightBlock = ck3GeneTemplate.AgeSexWeightBlocks[irCharacter.AgeSex];
		var ck3ObjectName = ck3WeightBlock.GetMatchingObject(percentage) ?? ck3WeightBlock.ObjectNames.First();

		var ck3GeneTemplateRecessive = GetAccessoryTemplateById(ck3Gene, ck3GeneTemplateNameRecessive);
		var ck3WeightBlockRecessive = ck3GeneTemplateRecessive.AgeSexWeightBlocks[irCharacter.AgeSex];
		var ck3ObjectNameRecessive = ck3WeightBlockRecessive.GetMatchingObject(percentage) ?? ck3WeightBlockRecessive.ObjectNames.First();

		return new DNAAccessoryGeneValue(ck3GeneTemplateName, ck3ObjectName, ck3WeightBlock, ck3GeneTemplateNameRecessive, ck3ObjectNameRecessive, ck3WeightBlockRecessive);
	}

	private AccessoryGeneTemplate GetAccessoryTemplateById(AccessoryGene gene, string templateId) {
		var templatesById = accessoryTemplatesByIdByGeneId[gene.Id];
		if (templatesById.TryGetValue(templateId, out var template)) {
			return template;
		}
		// Preserve the exception type from the previous linear lookup for malformed gene definitions.
		return gene.GeneTemplates.First(t => t.Id == templateId);
	}

	private void BuildColorConversionCaches(
		IPixelCollection<ushort> ck3HairPalettePixels,
		IPixelCollection<ushort> ck3SkinPalettePixels,
		IPixelCollection<ushort> ck3EyePalettePixels
	) {
		BuildColorConversionCache(ck3HairPalettePixels, ck3HairColorToPaletteCoordinatesDict);
		BuildColorConversionCache(ck3SkinPalettePixels, ck3SkinColorToPaletteCoordinatesDict);
		BuildColorConversionCache(ck3EyePalettePixels, ck3EyeColorToPaletteCoordinatesDict);
	}

	private static void BuildColorConversionCache(
		IPixelCollection<ushort> ck3PalettePixels,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3ColorToCoordinatesDict
	) {
		foreach (var pixel in ck3PalettePixels) {
			var color = pixel.ToColor();
			if (color is null) {
				continue;
			}

			var coordinates = new DNA.PaletteCoordinates { X = (ushort) pixel.X, Y = (ushort) pixel.Y };
			ck3ColorToCoordinatesDict[color] = coordinates;
		}
	}

	private static DNA.PaletteCoordinates GetPaletteCoordinates(
		PaletteCoordinates irPaletteCoordinates,
		IPixelCollection<ushort> irPalettePixels,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3ColorToCoordinatesDict
	) {
		var irColor = irPalettePixels.GetPixel(irPaletteCoordinates.X, irPaletteCoordinates.Y).ToColor();
		if (irColor is not null) {
			return GetCoordinatesOfClosestCK3Color(irColor, ck3ColorToCoordinatesDict);
		}

		Logger.Warn($"Cannot get color from palette {irPalettePixels}!");
		return new DNA.PaletteCoordinates();
	}

	private static DNA.PaletteCoordinates GetCachedPaletteCoordinates(
		PaletteCoordinates irPaletteCoordinates,
		IPixelCollection<ushort> irPalettePixels,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3ColorToCoordinatesDict,
		ConcurrentDictionary<(ushort X, ushort Y), DNA.PaletteCoordinates> irCoordinatesCache,
		object irPaletteLock
	) {
		return irCoordinatesCache.GetOrAdd(
			((ushort)irPaletteCoordinates.X, (ushort)irPaletteCoordinates.Y),
			key => {
				lock (irPaletteLock) {
					return GetPaletteCoordinates(
						new PaletteCoordinates { X = key.X, Y = key.Y },
						irPalettePixels,
						ck3ColorToCoordinatesDict
					);
				}
			}
		);
	}

	private static DNA.PaletteCoordinates GetCoordinatesOfClosestCK3Color(
		IMagickColor<ushort> irColor,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3ColorToCoordinatesDict
	) {
		if (ck3ColorToCoordinatesDict.TryGetValue(irColor, out var foundCoordinates)) {
			return foundCoordinates;
		}

		// The closest-color search reads the whole palette dictionary, so misses are serialized.
		// This keeps the result independent of parallel DNA conversion timing.
		lock (ck3ColorToCoordinatesDict) {
			if (ck3ColorToCoordinatesDict.TryGetValue(irColor, out foundCoordinates)) {
				return foundCoordinates;
			}

			// Find the closest color in the CK3 palette with the 3D distance formula.
			var closestColorCoordinates = FindClosestColor(irColor, ck3ColorToCoordinatesDict);
			ck3ColorToCoordinatesDict[irColor] = closestColorCoordinates;
			return closestColorCoordinates;
		}
	}

	// Finds the CK3 palette color closest to the given color with the 3D distance formula.
	// Uses exact integer distance math and first-minimum semantics, equivalent to the previous
	// MinBy implementation but without per-element Math.Pow and delegate overhead.
	internal static DNA.PaletteCoordinates FindClosestColor(
		IMagickColor<ushort> irColor,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3ColorToCoordinatesDict
	) {
		IMagickColor<ushort>? closestColor = null;
		var closestCoordinates = default(DNA.PaletteCoordinates);
		long closestDistanceSquared = long.MaxValue;
		foreach (var pair in ck3ColorToCoordinatesDict) {
			var key = pair.Key;
			long redDelta = key.R - irColor.R;
			long greenDelta = key.G - irColor.G;
			long blueDelta = key.B - irColor.B;
			long distanceSquared = (redDelta * redDelta) + (greenDelta * greenDelta) + (blueDelta * blueDelta);
			if (distanceSquared < closestDistanceSquared) {
				closestDistanceSquared = distanceSquared;
				closestColor = key;
				closestCoordinates = pair.Value;
				if (distanceSquared == 0) {
					break; // cannot get closer than an exact match
				}
			}
		}
		if (closestColor is null) {
			throw new InvalidOperationException("Sequence contains no elements."); // match MinBy behavior on empty input
		}
		return closestCoordinates;
	}

	private static void ConvertEyeAccessories(
		Imperator.Characters.Character irCharacter,
		PortraitData irPortraitData,
		Dictionary<string, DNAColorGeneValue> colorDNAValues,
		Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues,
		GenesDB ck3GenesDB,
		ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3EyeColorToPaletteCoordinatesDict
	) {
		const string blindfoldGeneId = "special_headgear_spectacles";
		const string blindfoldTemplateId = "blindfold";
		var irEyeAccessoryGeneTemplateName = irPortraitData.AccessoryGenesDict["eye_accessory"].GeneTemplate;
		switch (irEyeAccessoryGeneTemplateName) {
			case "normal_eyes":
				break;
			case "eyepatch_1":
			case "eyepatch_2":
				AddEyePatchAccessory(irCharacter, accessoryDNAValues, ck3GenesDB);
				break;
			case "blindfold_1":
				if (!ck3GenesDB.SpecialAccessoryGenes.TryGetValue(blindfoldGeneId, out var blindfoldGene)) {
					Logger.Warn($"{blindfoldGeneId} not found in CK3 special accessory genes!");
					break;
				}
				if (!blindfoldGene.GeneTemplates.TryGetValue(blindfoldTemplateId, out var blindfoldTemplate)) {
					Logger.Warn($"{blindfoldTemplateId} not found in CK3 special accessory genes!");
					break;
				}

				if (blindfoldTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? blindfoldWeightBlock)) {
					var blindfoldObjectName = blindfoldWeightBlock.GetMatchingObject(1) ?? blindfoldWeightBlock.ObjectNames.Last();
					accessoryDNAValues[blindfoldGeneId] = new(blindfoldTemplate.Id, blindfoldObjectName, blindfoldWeightBlock);
				}

				break;
			case "blind_eyes":
				AddBlindEyesAccessory(irCharacter, accessoryDNAValues, ck3GenesDB);
				break;
			case "red_eyes":
				SetRedEyes(colorDNAValues, ck3EyeColorToPaletteCoordinatesDict);
				break;
			default:
				Logger.Warn($"Unhandled eye accessory gene template name: {irEyeAccessoryGeneTemplateName}");
				break;
		}
		if (irCharacter.Traits.Contains("blind")) {
			var blindEyesTemplateFromTrait = ck3GenesDB.AccessoryGenes["eye_accessory"].GeneTemplates["blind_eyes"];
			if (blindEyesTemplateFromTrait.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? blindEyesWeighBlock)) {
				var blindEyesObjectName = blindEyesWeighBlock.GetMatchingObject(1) ?? blindEyesWeighBlock.ObjectNames.Last();
				accessoryDNAValues["eye_accessory"] = new(blindEyesTemplateFromTrait.Id, blindEyesObjectName, blindEyesWeighBlock);
			}

			if (!ck3GenesDB.SpecialAccessoryGenes.TryGetValue(blindfoldGeneId, out var blindfoldGene)) {
				Logger.Warn($"{blindfoldGeneId} not found in CK3 special accessory genes!");
			} else if (!blindfoldGene.GeneTemplates.TryGetValue(blindfoldTemplateId, out var blindfoldTemplate)) {
				Logger.Warn($"{blindfoldTemplateId} not found in CK3 special accessory genes!");
			} else if (blindfoldTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? blindfoldWeighBlock)) {
				var blindfoldObjectName = blindfoldWeighBlock.GetMatchingObject(1) ?? blindfoldWeighBlock.ObjectNames.Last();
				accessoryDNAValues[blindfoldGeneId] = new(blindfoldTemplate.Id, blindfoldObjectName, blindfoldWeighBlock);
			}
		} else if (irCharacter.Traits.Contains("one_eyed")) {
			var eyePatchTemplateFromTrait = ck3GenesDB.SpecialAccessoryGenes["special_headgear_spectacles"]
				.GeneTemplates["eye_patch"];
			if (eyePatchTemplateFromTrait.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? eyePatchWeighBlock)) {
				var eyePatchObjectName = eyePatchWeighBlock.GetMatchingObject(1) ?? eyePatchWeighBlock.ObjectNames.Last();
				accessoryDNAValues["special_headgear_spectacles"] = new(eyePatchTemplateFromTrait.Id, eyePatchObjectName, eyePatchWeighBlock);
			}
		}
	}

	private static void SetRedEyes(Dictionary<string, DNAColorGeneValue> colorDNAValues, ConcurrentDictionary<IMagickColor<ushort>, DNA.PaletteCoordinates> ck3EyeColorToPaletteCoordinatesDict)
	{
		var magickRed = new MagickColor("#ff0000");
		var redEyeCoordinates = GetCoordinatesOfClosestCK3Color(magickRed, ck3EyeColorToPaletteCoordinatesDict);
		colorDNAValues["eye_color"] = colorDNAValues["eye_color"] with {
			X = (byte)(redEyeCoordinates.X/2),
			Y = (byte)(redEyeCoordinates.Y/2)
		};
	}

	private static void AddBlindEyesAccessory(Imperator.Characters.Character irCharacter, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues, GenesDB ck3GenesDB)
	{
		var blindEyesTemplateFromGeneTemplate = ck3GenesDB.AccessoryGenes["eye_accessory"]
			.GeneTemplates["blind_eyes"];
		if (blindEyesTemplateFromGeneTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? blindEyesWeightBlock)) {
			var blindEyesObjectName = blindEyesWeightBlock.GetMatchingObject(1) ?? blindEyesWeightBlock.ObjectNames.Last();
			accessoryDNAValues["eye_accessory"] = new(blindEyesTemplateFromGeneTemplate.Id, blindEyesObjectName, blindEyesWeightBlock);
		}
	}

	private static void AddEyePatchAccessory(Imperator.Characters.Character irCharacter, Dictionary<string, DNAAccessoryGeneValue> accessoryDNAValues, GenesDB ck3GenesDB) {
		var eyePatchTemplate = ck3GenesDB.SpecialAccessoryGenes["special_headgear_spectacles"]
			.GeneTemplates["eye_patch"];
		if (eyePatchTemplate.AgeSexWeightBlocks.TryGetValue(irCharacter.AgeSex, out WeightBlock? eyePatchWeightBlock)) {
			var eyePatchObjectName = eyePatchWeightBlock.GetMatchingObject(1) ?? eyePatchWeightBlock.ObjectNames.Last();
			accessoryDNAValues["special_headgear_spectacles"] = new(eyePatchTemplate.Id, eyePatchObjectName, eyePatchWeightBlock);
		}
	}

	private DNAGeneValue GetAgeGeneValue(Imperator.Characters.Character irCharacter) {
		// Age is not stored in I:R character DNA.
		const string ck3AgeGeneName = "gene_age";
		if (!morphGenesById.ContainsKey(ck3AgeGeneName)) {
			throw new InvalidOperationException($"Could not find CK3 morph gene {ck3AgeGeneName}!");
		}
		var possibleAgeTemplateIds = ageMorphTemplateIds;
		var selectedTemplateName = possibleAgeTemplateIds[(int)(irCharacter.Id % (ulong)possibleAgeTemplateIds.Length)];
		var selectedTemplateRecessiveName = possibleAgeTemplateIds[(int)(irCharacter.Age % possibleAgeTemplateIds.Length)];

		return new DNAGeneValue {
			TemplateName = selectedTemplateName,
			IntSliderValue = 128,
			TemplateRecessiveName = selectedTemplateRecessiveName,
			IntSliderValueRecessive = 128
		};
	}
}