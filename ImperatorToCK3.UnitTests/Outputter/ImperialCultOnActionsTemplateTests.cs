using DotLiquid;
using ImperatorToCK3;
using System;
using System.Globalization;
using System.IO;
using Xunit;

namespace ImperatorToCK3.UnitTests.Outputter;

public class ImperialCultOnActionsTemplateTests {
	[Fact]
	public void RenderedTemplateContainsImperialCultTemporalHofSetup() {
		var templatePath = Path.Combine("TestFiles", "IRToCK3_on_actions.txt.liquid");
		Assert.True(File.Exists(templatePath));

		var template = Template.Parse(File.ReadAllText(templatePath));
		var renderedTemplate = template.Render(new Configuration().GetLiquidVariables(), CultureInfo.InvariantCulture);

		Assert.Contains("has_variable = irtock3_ir_gov", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("var:irtock3_ir_gov ?= flag:imperial_cult", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("var:irtock3_ir_gov ?= flag:spartan_imperial_cult", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("any_independent_ruler", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("has_doctrine = doctrine_no_head", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("add_doctrine = doctrine_temporal_head", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("set_up_dynamic_temporal_hof_title_effect = {", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("NEW_HOLDER = scope:imperial_cult_ruler", renderedTemplate, StringComparison.Ordinal);
		Assert.Contains("remove_variable = irtock3_ir_gov", renderedTemplate, StringComparison.Ordinal);
		Assert.DoesNotContain("irtock3_imperial_cult_ruler", renderedTemplate, StringComparison.Ordinal);
	}
}
