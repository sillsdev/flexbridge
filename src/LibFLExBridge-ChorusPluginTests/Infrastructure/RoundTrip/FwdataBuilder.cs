// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using LibFLExBridgeChorusPlugin.Infrastructure;

namespace LibFLExBridgeChorusPluginTests.Infrastructure.RoundTrip
{
	/// <summary>
	/// Builds a small .fwdata document that the splitter and unifier accept.
	/// </summary>
	/// <remarks>
	/// A new builder already holds the stub objects every project needs: a LangProject that owns a LexDb and
	/// the other objects listed in <see cref="RequiredLangProjectOwnedObjects"/>. Add what a test cares about:
	/// <code>
	/// var fwdata = new FwdataBuilder()
	///     .AddCustomField("LexEntry", "Rank", "Integer")
	///     .AddUnownedObject("LexEntry", EntryGuid, new XElement("Custom", new XAttribute("name", "Rank"), new XAttribute("val", "3")))
	///     .AddOwnedObject(EntryGuid, "Senses", "LexSense", SenseGuid);
	/// </code>
	/// Property content is passed as <see cref="XElement"/>s (or anything else <see cref="XElement.Add(object)"/>
	/// takes), so any property the model knows can be added. Use <see cref="AddRt"/> for an object that
	/// needs full control.
	/// <para>
	/// Like LCM, <see cref="Build"/> writes every value-type property (Boolean, Integer, Time, GenDate, Guid and
	/// so on, custom fields included) that an object does not already have, with a default value taken from the
	/// model in <see cref="MetadataCache"/>. The split files must pass the plugin's validator
	/// (<see cref="SplitUnifyHarness.Split"/> checks), and it requires those properties.
	/// </para>
	/// </remarks>
	internal sealed class FwdataBuilder
	{
		internal static readonly Guid LangProjectGuid = new Guid("c1ed46ba-e382-11de-8a39-0800200c9a66");

		private static readonly HashSet<DataType> ValueTypes = new HashSet<DataType>
		{
			DataType.Boolean, DataType.GenDate, DataType.Guid, DataType.Integer, DataType.Float, DataType.Numeric, DataType.Time
		};

		/// <summary>
		/// The objects LangProject must own for the splitter and unifier to round trip a project:
		/// (LangProject property, class of the owned object). LangProject must also own at least one CmAgent in
		/// AnalyzingAgents; the builder adds one.
		/// </summary>
		/// <remarks>
		/// Without LexDb, MorphologicalData, MsFeatureSystem, PhFeatureSystem, PhonologicalData or AnalyzingAgents
		/// the split throws. Every real project has those. Without ResearchNotebook the split succeeds but the unify
		/// throws, because the unifier expects a notebook that the splitter writes only when the object exists.
		/// GenreList, TextMarkupTags and TranslationTags are not required (older projects may lack them), but are
		/// included so the stub looks like a new project; drop one with <see cref="RemoveLangProjectOwnedObject"/>.
		/// </remarks>
		internal static readonly IReadOnlyList<KeyValuePair<string, string>> RequiredLangProjectOwnedObjects = new[]
		{
			new KeyValuePair<string, string>("GenreList", "CmPossibilityList"),
			new KeyValuePair<string, string>("LexDb", "LexDb"),
			new KeyValuePair<string, string>("MorphologicalData", "MoMorphData"),
			new KeyValuePair<string, string>("MsFeatureSystem", "FsFeatureSystem"),
			new KeyValuePair<string, string>("PhFeatureSystem", "FsFeatureSystem"),
			new KeyValuePair<string, string>("PhonologicalData", "PhPhonData"),
			new KeyValuePair<string, string>("ResearchNotebook", "RnResearchNbk"),
			new KeyValuePair<string, string>("TextMarkupTags", "CmPossibilityList"),
			new KeyValuePair<string, string>("TranslationTags", "CmPossibilityList")
		};

		private readonly List<XElement> _customFields = new List<XElement>();
		// The <rt> elements, in the order added.
		private readonly List<XElement> _objects = new List<XElement>();
		private readonly int _modelVersion;

		internal FwdataBuilder()
			: this(MetadataCache.MaximumModelVersion)
		{
		}

		internal FwdataBuilder(int modelVersion)
		{
			_modelVersion = modelVersion;
			AddRt(new XElement(FlexBridgeConstants.RtTag,
				new XAttribute(FlexBridgeConstants.Class, FlexBridgeConstants.LangProject),
				new XAttribute(FlexBridgeConstants.GuidStr, LangProjectGuid),
				new XElement(FlexBridgeConstants.AnalyzingAgents)));
			// Fixed guids keep the split files (for example, which Lexicon_NN.lexdb bucket a guid lands in) stable from run to run.
			var i = 0;
			foreach (var owned in RequiredLangProjectOwnedObjects)
				AddOwnedObject(LangProjectGuid, owned.Key, owned.Value, StubGuid(++i));
			AddOwnedObject(LangProjectGuid, FlexBridgeConstants.AnalyzingAgents, FlexBridgeConstants.CmAgent, StubGuid(++i));
		}

		/// <summary>The guid of the stub LexDb that LangProject owns.</summary>
		internal Guid LexDbGuid
		{
			get { return OwnedGuid(LangProjectGuid, FlexBridgeConstants.LexDb); }
		}

		/// <summary>
		/// Declare a custom field in the AdditionalFields element.
		/// <paramref name="type"/> is the fwdata type name, such as "Integer", "String", "MultiUnicode" or "OC".
		/// </summary>
		internal FwdataBuilder AddCustomField(string className, string name, string type, params object[] extraAttributes)
		{
			_customFields.Add(new XElement(FlexBridgeConstants.CustomField,
				new XAttribute(FlexBridgeConstants.Name, name),
				new XAttribute(FlexBridgeConstants.Class, className),
				new XAttribute("type", type),
				extraAttributes));
			return this;
		}

		/// <summary>Add an object with no owner, such as a LexEntry.</summary>
		internal FwdataBuilder AddUnownedObject(string className, Guid guid, params object[] content)
		{
			return AddRt(NewRt(className, guid, content));
		}

		/// <summary>
		/// Add an object owned by <paramref name="ownerGuid"/> (already added) in its <paramref name="owningProperty"/>.
		/// The owner gets an &lt;objsur t='o'/&gt; in that property, after any it already has.
		/// </summary>
		internal FwdataBuilder AddOwnedObject(Guid ownerGuid, string owningProperty, string className, Guid guid, params object[] content)
		{
			var owner = GetRt(ownerGuid);
			var property = owner.Element(owningProperty);
			if (property == null)
			{
				property = new XElement(owningProperty);
				owner.Add(property);
			}
			property.Add(new XElement(FlexBridgeConstants.Objsur,
				new XAttribute(FlexBridgeConstants.GuidStr, guid),
				new XAttribute("t", "o")));

			var rt = NewRt(className, guid, content);
			rt.Add(new XAttribute(FlexBridgeConstants.OwnerGuid, ownerGuid));
			return AddRt(rt);
		}

		/// <summary>Add an &lt;rt&gt; element as is. The caller handles ownerguid and the owner's objsur.</summary>
		internal FwdataBuilder AddRt(XElement rt)
		{
			var guid = SplitUnifyHarness.GuidOf(rt);
			if (_objects.Any(obj => SplitUnifyHarness.GuidOf(obj) == guid))
				throw new ArgumentException("An object with guid " + guid + " was already added.", "rt");
			_objects.Add(rt);
			return this;
		}

		/// <summary>
		/// Remove a stub object LangProject owns in <paramref name="owningProperty"/>, such as "GenreList",
		/// along with the LangProject property that refers to it. The removed object must own nothing.
		/// </summary>
		internal FwdataBuilder RemoveLangProjectOwnedObject(string owningProperty)
		{
			var ownedGuid = OwnedGuid(LangProjectGuid, owningProperty);
			GetRt(LangProjectGuid).Element(owningProperty).Remove();
			_objects.Remove(GetRt(ownedGuid));
			return this;
		}

		/// <summary>The &lt;rt&gt; element with the given guid, for a test that wants to change a stub object.</summary>
		internal XElement GetRt(Guid guid)
		{
			var rt = _objects.FirstOrDefault(obj => SplitUnifyHarness.GuidOf(obj) == guid);
			if (rt == null)
				throw new ArgumentException("No object with guid " + guid + " has been added.", "guid");
			return rt;
		}

		internal XDocument Build()
		{
			// The splitter upgrades the process-wide cache to the file's version; do the same so the defaults
			// come from the model the split files will be validated against.
			var mdc = MetadataCache.MdCache;
			if (mdc.ModelVersion < _modelVersion)
				mdc.UpgradeToVersion(_modelVersion);
			var root = new XElement("languageproject", new XAttribute("version", _modelVersion));
			if (_customFields.Count > 0)
				root.Add(new XElement(FlexBridgeConstants.AdditionalFieldsTag, _customFields.Select(cf => new XElement(cf))));
			root.Add(_objects.Select(rt => WithValueTypeDefaults(mdc, new XElement(rt))));
			return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
		}

		public override string ToString()
		{
			var doc = Build();
			return doc.Declaration + Environment.NewLine + doc;
		}

		private Guid OwnedGuid(Guid ownerGuid, string owningProperty)
		{
			return SplitUnifyHarness.GuidOf(GetRt(ownerGuid).Element(owningProperty).Element(FlexBridgeConstants.Objsur));
		}

		private static Guid StubGuid(int i)
		{
			return new Guid(string.Format("00000000-0000-0000-0000-{0:x12}", i));
		}

		/// <summary>Add each value-type property, model or custom, that <paramref name="rt"/> lacks, with a default value.</summary>
		private XElement WithValueTypeDefaults(MetadataCache mdc, XElement rt)
		{
			var classInfo = mdc.GetClassInfo(rt.Attribute(FlexBridgeConstants.Class).Value);
			if (classInfo == null)
				return rt; // Let the validator report the unknown class.

			foreach (var property in classInfo.AllProperties.Where(prop => !prop.IsCustomProperty && ValueTypes.Contains(prop.DataType)))
			{
				if (rt.Element(property.PropertyName) == null)
					rt.Add(new XElement(property.PropertyName, new XAttribute(FlexBridgeConstants.Val, DefaultValue(property.DataType))));
			}

			foreach (var customField in _customFields)
			{
				DataType dataType;
				if (!Enum.TryParse(customField.Attribute("type").Value, out dataType) || !ValueTypes.Contains(dataType)
					|| !classInfo.IsOrInheritsFrom(customField.Attribute(FlexBridgeConstants.Class).Value))
					continue;
				var name = customField.Attribute(FlexBridgeConstants.Name).Value;
				if (rt.Elements(FlexBridgeConstants.Custom).Any(custom => custom.Attribute(FlexBridgeConstants.Name).Value == name))
					continue;
				rt.Add(new XElement(FlexBridgeConstants.Custom,
					new XAttribute(FlexBridgeConstants.Name, name),
					new XAttribute(FlexBridgeConstants.Val, DefaultValue(dataType))));
			}
			return rt;
		}

		private static string DefaultValue(DataType dataType)
		{
			switch (dataType)
			{
				case DataType.Boolean:
					return "False";
				case DataType.Guid:
					return Guid.Empty.ToString();
				case DataType.Time:
					return "2026-1-1 00:00:00.000";
				default: // Integer, Float, Numeric, GenDate
					return "0";
			}
		}

		private static XElement NewRt(string className, Guid guid, object[] content)
		{
			return new XElement(FlexBridgeConstants.RtTag,
				new XAttribute(FlexBridgeConstants.Class, className),
				new XAttribute(FlexBridgeConstants.GuidStr, guid),
				content);
		}
	}
}
