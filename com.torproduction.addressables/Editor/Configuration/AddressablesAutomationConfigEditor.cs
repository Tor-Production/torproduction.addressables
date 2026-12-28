using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace TorProduction.Addressables.Editor {
	[CustomEditor(typeof(AddressablesAutomationConfig))]
	[CanEditMultipleObjects]
	internal sealed class AddressablesAutomationConfigEditor : UnityEditor.Editor {
		// An IMGUI host can call this directly. Never fall back to Editor.DrawDefaultInspector.
		public override void OnInspectorGUI() {
			EditorGUILayout.HelpBox("Open this configuration in the Unity Inspector to edit its rules.", MessageType.Info);
		}

		public override VisualElement CreateInspectorGUI() {
			if (serializedObject.isEditingMultipleObjects) {
				return new HelpBox("Select one configuration to inspect or edit its rules.", HelpBoxMessageType.Info);
			}

			var config = (AddressablesAutomationConfig)target;
			var root = new VisualElement();
			var authoring = new VisualElement();
			var diagnostics = new Diagnostics(config);
			var validate = new Button(diagnostics.Validate) { text = "Validate Rules" };
			root.Add(authoring);
			root.Add(validate);
			root.Add(diagnostics);

			var shape = (config.SchemaVersion, config.GroupRules.Count, config.SceneRules.Count);
			BuildAuthoring(authoring, serializedObject);
			validate.SetEnabled(config.SchemaVersion == AddressablesAutomationConfig.CurrentSchemaVersion);

			// Moving or deleting a source folder changes validation without editing the rule.
			void ProjectChanged() {
				if (config == null) {
					return;
				}
				authoring.Query<SourceFolderField>().ForEach(field => field.Refresh());
				diagnostics.Invalidate();
			}
			root.RegisterCallback<AttachToPanelEvent>(_ => {
				EditorApplication.projectChanged += ProjectChanged;
				// A detached Inspector may have missed a move without any change to the GUID.
				ProjectChanged();
			});
			root.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.projectChanged -= ProjectChanged);

			// Unity binds the returned tree. Only replace its fields when their paths or schema change,
			// so typing and Undo keep the active control and Unity's normal serialized edit history.
			root.TrackSerializedObjectValue(serializedObject, updated => {
				diagnostics.Invalidate();
				var current = (config.SchemaVersion, config.GroupRules.Count, config.SceneRules.Count);
				if (current != shape) {
					shape = current;
					authoring.Unbind();
					authoring.Clear();
					BuildAuthoring(authoring, updated);
					authoring.Bind(updated);
					validate.SetEnabled(config.SchemaVersion == AddressablesAutomationConfig.CurrentSchemaVersion);
				}
			});
			return root;
		}

		internal sealed class Diagnostics : VisualElement {
			private readonly AddressablesAutomationConfig m_config;
			private readonly HelpBox m_status = new HelpBox();
			private readonly Foldout m_advanced = new Foldout { text = "Advanced (read-only)", value = false };
			private readonly VisualElement m_findings = new VisualElement();
			private readonly VisualElement m_details = new VisualElement();

			internal Diagnostics(AddressablesAutomationConfig config) {
				m_config = config;
				m_status.style.display = DisplayStyle.None;
				Add(m_status);
				Add(m_advanced);
				m_advanced.Add(m_findings);
				m_advanced.Add(m_details);
				m_advanced.RegisterValueChangedCallback(_ => RefreshDetails());
			}

			internal void Validate() => ShowValidation(m_config, m_status, m_findings);

			internal void RefreshDetails() {
				if (m_advanced.value) {
					ShowDetails(m_details, m_config);
				}
			}

			internal void Invalidate() {
				m_status.style.display = DisplayStyle.None;
				m_findings.Clear();
				RefreshDetails();
			}
		}

		private static void BuildAuthoring(VisualElement parent, SerializedObject data) {
			var version = data.FindProperty("m_schemaVersion").intValue;
			if (version != AddressablesAutomationConfig.CurrentSchemaVersion) {
				parent.Add(new HelpBox(version switch {
						0 or 1 or 2 => "Select this asset in Project Settings > Tor Production > Addressables Automation and use Back Up and Migrate Configuration Asset before editing.",
						< 0 => "This configuration has an unsupported schema. Editing is disabled.",
						_ => "This configuration requires a newer package. Editing is disabled."
					},
					HelpBoxMessageType.Warning));
				return;
			}

			AddRules(parent, data.FindProperty("m_groupRules"), false);
			AddRules(parent, data.FindProperty("m_sceneRules"), true);
			var dependencies = new Foldout { text = "Dependency Analysis", value = true };
			AddDestination(dependencies, data.FindProperty("m_dependencySettings"));
			parent.Add(dependencies);
		}

		private static void AddRules(VisualElement parent, SerializedProperty rules, bool scenes) {
			var title = scenes ? "Scene Rules" : "Group Rules";
			var section = new Foldout { text = $"{title} ({rules.arraySize})", value = true };
			parent.Add(section);
			if (rules.arraySize == 0) {
				section.Add(new Label("No rules configured."));
			}

			// Binding a whole rule would also expose its serialized identities and nested arrays.
			for (var index = 0; index < rules.arraySize; index++) {
				var rule = rules.GetArrayElementAtIndex(index);
				section.Add(new SourceFolderField(rule.FindPropertyRelative("m_sourceFolderGuid"), index + 1));
				if (scenes) {
					section.Add(new PropertyField(rule.FindPropertyRelative("m_mode")));
				}
				AddDestination(section, rule);
				section.Add(new PropertyField(rule.FindPropertyRelative("m_addressPolicy")));
				section.Add(new PropertyField(rule.FindPropertyRelative("m_addressPrefix")));
				section.Add(new PropertyField(rule.FindPropertyRelative(scenes ? "m_category" : "m_labelPolicy")));
				section.Add(new PropertyField(rule.FindPropertyRelative("m_requiredLabels")));
			}
		}

		private static void AddDestination(VisualElement parent, SerializedProperty settings) {
			var guid = settings.FindPropertyRelative("m_destinationGroupGuid");
			var name = new PropertyField(settings.FindPropertyRelative("m_destinationGroupName"), "Destination Group");
			// A stored name is a fallback. Editing it alone must not appear to retarget a bound group.
			void Refresh(SerializedProperty property) {
				var bound = !string.IsNullOrEmpty(property.stringValue);
				name.SetEnabled(!bound);
				name.tooltip = bound ? "The stored name is a fallback for a linked group. See Advanced for its identity." : "";
			}
			Refresh(guid);
			name.TrackPropertyValue(guid, Refresh);
			parent.Add(name);
		}

		private static void ShowValidation(AddressablesAutomationConfig config, HelpBox status, VisualElement findings) {
			var report = AddressablesAutomationValidator.ValidateInspectorRules(config);
			findings.Clear();
			status.style.display = DisplayStyle.Flex;
			var warnings = report.Diagnostics.Any(item => item.Severity == ConfigurationDiagnosticSeverity.Warning);
			if (!report.IsValid) {
				status.messageType = HelpBoxMessageType.Error;
				status.text = "Rule validation found errors.";
			} else if (warnings) {
				status.messageType = HelpBoxMessageType.Warning;
				status.text = "Rule validation found warnings.";
			} else {
				status.messageType = HelpBoxMessageType.Info;
				status.text = "Local rules passed. Use Project Settings and Analyze to check project setup, groups and labels.";
			}
			if (report.Diagnostics.Count == 0) {
				return;
			}

			status.text += $" See Advanced for details ({report.Diagnostics.Count}).";
			Heading(findings, "Validation");
			foreach (var item in report.Diagnostics) {
				Text(findings, $"{item.Severity} · {item.Location}\n{item.Message}");
			}
		}

		private static void ShowDetails(VisualElement parent, AddressablesAutomationConfig config) {
			parent.Clear();
			Text(parent, $"Schema version: {config.SchemaVersion}");
			for (var index = 0; index < config.GroupRules.Count; index++) {
				var rule = config.GroupRules[index];
				Heading(parent, $"Group rule {index + 1} · Groups[{index}]");
				if (rule != null) {
					RuleDetails(parent, rule.SourceFolderGuid, rule.ExcludedNestedFolderGuids, rule.DestinationGroupGuid);
					foreach (var filter in rule.AssemblyQualifiedTypeFilters) {
						Text(parent, $"Type filter: {filter}");
					}
				}
			}
			for (var index = 0; index < config.SceneRules.Count; index++) {
				var rule = config.SceneRules[index];
				Heading(parent, $"Scene rule {index + 1} · Scenes[{index}]");
				if (rule != null) {
					RuleDetails(parent, rule.SourceFolderGuid, rule.ExcludedNestedFolderGuids, rule.DestinationGroupGuid);
				}
			}
			Heading(parent, "Dependency Analysis");
			Text(parent, $"Destination group GUID: {config.DependencySettings?.DestinationGroupGuid}");
			Heading(parent, $"Managed scenes ({config.ManagedScenes.Count})");
			foreach (var scene in config.ManagedScenes) {
				if (scene != null) {
					Text(parent, $"{scene.LastKnownPath} · {scene.Mode}\nScene GUID: {scene.SceneGuid}\n" +
						$"Address: {scene.ManagedAddress}\nDestination: {scene.DestinationGroupName}\n" +
						$"Group GUID: {scene.DestinationGroupGuid}\nLabels: {string.Join(", ", scene.ManagedLabels)}");
				}
			}
		}

		private static void RuleDetails(VisualElement parent, string source, IReadOnlyList<string> exclusions, string group) {
			Text(parent, $"Source folder GUID: {source}\nDestination group GUID: {group}");
			foreach (var folder in exclusions) {
				Text(parent, $"Excluded folder GUID: {folder}");
			}
		}

		private static Label Heading(VisualElement parent, string text) {
			var label = Text(parent, text);
			label.style.unityFontStyleAndWeight = FontStyle.Bold;
			label.style.marginTop = 6;
			return label;
		}

		private static Label Text(VisualElement parent, string text) {
			var label = new Label(text) { enableRichText = false, selection = { isSelectable = true } };
			label.style.whiteSpace = WhiteSpace.Normal;
			parent.Add(label);
			return label;
		}
	}
}
