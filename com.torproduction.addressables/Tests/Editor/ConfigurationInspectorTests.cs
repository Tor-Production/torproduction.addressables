using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Presets;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace TorProduction.Addressables.Editor.Tests {
	internal sealed class ConfigurationInspectorTests {
		private const string Group = "m_groupRules.Array.data[0].";
		private const string Scene = "m_sceneRules.Array.data[0].";
		private const string FolderGuid = "11111111111111111111111111111111";
		private const string GroupGuid = "22222222222222222222222222222222";
		private const string MissingType = "Missing.Type, Missing.Assembly";

		private AddressablesAutomationConfig m_config;
		private UnityEditor.Editor m_editor;
		private string m_fixtureFolder;

		[SetUp]
		public void SetUp() {
			m_fixtureFolder = null;
			m_config = ScriptableObject.CreateInstance<AddressablesAutomationConfig>();
			m_config.ReplaceWithCurrentSchema(
				new[] { new GroupSyncRule(FolderGuid, new[] { "lost-folder" }, GroupGuid, "Content", "original",
					GroupAddressPolicy.PreserveExisting, ExistingLabelPolicy.Exact, new[] { "keep" }, new[] { MissingType }) },
				new[] { new SceneFolderRule("missing", Array.Empty<string>(), SceneFolderMode.Addressable,
					"", "Levels", "category", "levels", SceneAddressPolicy.PreserveManagedAddress, new[] { "bonus" }) },
				new[] { new ManagedSceneRecord("prior-scene", "Assets/Old.unity", SceneFolderMode.Addressable,
					"old-address", "prior-group", "Old Group", new[] { "prior-label" }) },
				new DependencyAnalysisSettings("dependency-guid", "Shared"));
		}

		[TearDown]
		public void TearDown() {
			if (m_editor != null) {
				Object.DestroyImmediate(m_editor);
			}
			if (m_config != null) {
				Undo.ClearUndo(m_config);
				if (!EditorUtility.IsPersistent(m_config)) {
					Object.DestroyImmediate(m_config);
				}
			}
			if (m_fixtureFolder != null) {
				Assert.That(AssetDatabase.DeleteAsset(m_fixtureFolder), Is.True);
			}
		}

		private string SaveFixture() {
			var folder = "Assets/__ConfigInspector_" + Guid.NewGuid().ToString("N");
			Assert.That(AssetDatabase.IsValidFolder(folder), Is.False);
			Assert.That(AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder)), Is.Not.Empty);
			m_fixtureFolder = folder;
			Assert.That(AssetDatabase.CreateFolder(folder, "Editor"), Is.Not.Empty);
			var path = folder + "/Editor/Config.asset";
			AssetDatabase.CreateAsset(m_config, path);
			Assert.That(EditorUtility.IsDirty(m_config), Is.False);
			return path;
		}

		[Test]
		public void InspectorHeader_DisallowsPresetsThatCouldReplaceManagedState() {
			var presetType = new PresetType(m_config);
			Assert.That(presetType.IsValid(), Is.False);
			Assert.That(presetType.IsValidDefault(), Is.False);
		}

		[Test]
		public void Inspector_BindsOnlyAuthoringFields_AndKeepsBoundGroupNamesReadOnly() {
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var root = Inspect();
			var fields = root.Query<PropertyField>().ToList();
			Assert.That(fields.Select(field => field.bindingPath), Is.EquivalentTo(new[] {
				Group + "m_destinationGroupName", Group + "m_addressPolicy", Group + "m_addressPrefix",
				Group + "m_labelPolicy", Group + "m_requiredLabels",
				Scene + "m_mode", Scene + "m_destinationGroupName", Scene + "m_addressPolicy",
				Scene + "m_addressPrefix", Scene + "m_category", Scene + "m_requiredLabels",
				"m_dependencySettings.m_destinationGroupName"
			}));
			Assert.That(fields.Single(field => field.bindingPath == Group + "m_destinationGroupName").enabledSelf, Is.False);
			Assert.That(fields.Single(field => field.bindingPath == Scene + "m_destinationGroupName").enabledSelf, Is.True);
			Assert.That(Advanced(root).value, Is.False);
			var visible = string.Join("\n", root.Query<Label>().ToList().Select(label => label.text));
			Assert.That(visible, Does.Not.Contain(FolderGuid).And.Not.Contain(GroupGuid).And.Not.Contain(MissingType));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
		}

		[TestCase(-1)]
		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		[TestCase(4)]
		public void Inspector_IncompatibleSchema_DoesNotEditOrMigrate(int version) {
			JsonUtility.FromJsonOverwrite("{\"m_schemaVersion\":" + version + "}", m_config);
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var root = Inspect();
			var message = root.Q<HelpBox>();
			Assert.That(message.messageType, Is.EqualTo(HelpBoxMessageType.Warning));
			Assert.That(message.text.Contains("Migrate"), Is.EqualTo(version >= 0 && version <= 2));
			Assert.That(root.Q<Button>().enabledSelf, Is.False);
			Assert.That(root.Q<PropertyField>(), Is.Null);
			Assert.That(root.Q<SourceFolderField>(), Is.Null);
			Assert.That(Advanced(root).value, Is.False);
			Assert.That(m_config.SchemaVersion, Is.EqualTo(version));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
		}

		[Test]
		public void Inspector_MixedSelection_DoesNotBindOrMergeArrays() {
			var other = ScriptableObject.CreateInstance<AddressablesAutomationConfig>();
			try {
				var first = JsonUtility.ToJson(m_config);
				var second = JsonUtility.ToJson(other);
				m_editor = UnityEditor.Editor.CreateEditor(new Object[] { m_config, other });
				Assert.That(m_editor, Is.TypeOf<AddressablesAutomationConfigEditor>());
				var root = m_editor.CreateInspectorGUI();
				Assert.That(root, Is.TypeOf<HelpBox>());
				Assert.That(root.Q<PropertyField>(), Is.Null);
				Assert.That(root.Q<SourceFolderField>(), Is.Null);
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(first));
				Assert.That(JsonUtility.ToJson(other), Is.EqualTo(second));
			} finally {
				Object.DestroyImmediate(other);
			}
		}

		[UnityTest]
		public IEnumerator Inspector_ValidationAndAdvancedAreInert_EditSupportsUndoAndRedo() {
			var scene = SceneManager.GetActiveScene();
			var sceneDirty = scene.isDirty;
			// Undo on an unsaved ScriptableObject can dirty the active scene.
			var path = SaveFixture();
			var bytes = File.ReadAllBytes(path);
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var root = Inspect();
			var advanced = Advanced(root);
			var data = m_editor.serializedObject;
			InspectorTestWindow window = null;
			try {
				// -nographics has no editor panels. Exercise the same renderers and serialized path directly.
				if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) {
					var diagnostics = root.Q<AddressablesAutomationConfigEditor.Diagnostics>();
					advanced.value = true;
					diagnostics.RefreshDetails();
					diagnostics.Validate();
				} else {
					window = ScriptableObject.CreateInstance<InspectorTestWindow>();
					window.ShowUtility();
					window.rootVisualElement.Add(root);
					root.Bind(data);
					yield return WaitForBinding(root);
					advanced.value = true;
					var validate = root.Query<Button>().ToList().Single(button => button.text == "Validate Rules");
					using (var submit = NavigationSubmitEvent.GetPooled()) {
						submit.target = validate;
						validate.SendEvent(submit);
					}
					yield return null;
				}
				var status = root.Q<AddressablesAutomationConfigEditor.Diagnostics>().Q<HelpBox>();
				Assert.That(status.style.display.value, Is.EqualTo(DisplayStyle.Flex));
				Assert.That(status.messageType, Is.EqualTo(HelpBoxMessageType.Error));
				Assert.That(advanced.Query<VisualElement>().ToList().OfType<IBindable>()
					.Where(element => !string.IsNullOrEmpty(element.bindingPath)), Is.Empty);
				Assert.That(advanced.Q<IntegerField>(), Is.Null);
				Assert.That(advanced.Q<ListView>(), Is.Null);
				var details = string.Join("\n", advanced.Query<Label>().ToList().Select(label => label.text));
				foreach (var value in new[] { "Schema version: 3", FolderGuid, "lost-folder", GroupGuid, MissingType,
					         "dependency-guid", "prior-scene", "Assets/Old.unity", "old-address", "prior-group", "prior-label" }) {
					Assert.That(details, Does.Contain(value));
				}
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
				Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
				Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
				Assert.That(data.hasModifiedProperties, Is.False);

				var fields = root.Query<PropertyField>().ToList();
				var prefix = fields.Single(field => field.bindingPath == Group + "m_addressPrefix");
				Undo.IncrementCurrentGroup();
				if (window == null) {
					data.FindProperty(prefix.bindingPath).stringValue = "edited";
					Assert.That(data.ApplyModifiedProperties(), Is.True);
				} else {
					Assert.That(fields.Single(field => field.bindingPath == Group + "m_destinationGroupName")
						.Q<TextField>().enabledInHierarchy, Is.False);
					prefix.Q<TextField>().value = "edited";
					yield return null;
					Assert.That(status.style.display.value, Is.EqualTo(DisplayStyle.None));
				}
				Undo.FlushUndoRecordObjects();
				var edited = before.Replace("\"m_addressPrefix\":\"original\"", "\"m_addressPrefix\":\"edited\"");
				Assert.That(edited, Is.Not.EqualTo(before));
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
				Assert.That(EditorUtility.IsDirty(m_config), Is.True);
				Undo.PerformUndo();
				yield return null;
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
				if (window != null) {
					Assert.That(prefix.Q<TextField>().value, Is.EqualTo("original"));
				}
				Undo.PerformRedo();
				yield return null;
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
				if (window != null) {
					Assert.That(prefix.Q<TextField>().value, Is.EqualTo("edited"));
				}
				Assert.That(scene.isDirty, Is.EqualTo(sceneDirty));
				Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			} finally {
				if (window != null) {
					window.rootVisualElement.Unbind();
					window.Close();
				}
			}
		}

		[Test]
		public void SavedAsset_EditSaveReimportAndReopen_PreserveGuidAndUnresolvedValues() {
			var json = JsonUtility.ToJson(m_config);
			var path = SaveFixture();
			var guid = AssetDatabase.AssetPathToGUID(path);
			var root = Inspect();
			var label = root.Query<PropertyField>().ToList().Single(field => field.bindingPath == Scene + "m_category");
			var data = m_editor.serializedObject;
			data.FindProperty(label.bindingPath).stringValue = "changed-category";
			Assert.That(data.ApplyModifiedPropertiesWithoutUndo(), Is.True);
			AssetDatabase.SaveAssetIfDirty(m_config);
			var bytes = File.ReadAllBytes(path);
			Object.DestroyImmediate(m_editor);
			AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
			m_config = AssetDatabase.LoadAssetAtPath<AddressablesAutomationConfig>(path);
			Inspect();
			Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
			Assert.That(m_config.SceneRules[0].Category, Is.EqualTo("changed-category"));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(json.Replace(
				"\"m_category\":\"category\"", "\"m_category\":\"changed-category\"")));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			Assert.That(EditorUtility.IsDirty(m_config), Is.False);
		}

		private DefaultAsset CreateFolder(string name) {
			Assert.That(AssetDatabase.CreateFolder(m_fixtureFolder, name), Is.Not.Empty);
			return AssetDatabase.LoadAssetAtPath<DefaultAsset>(m_fixtureFolder + "/" + name);
		}

		private static string AbsolutePath(Object asset) =>
			Path.GetFullPath(AssetDatabase.GetAssetPath(asset)).Replace('\\', '/');

		[Test]
		public void SourceFolder_PickerAndDropStoreSameGuid_OnlyAfterConfirmation() {
			JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(m_config).Replace(FolderGuid, ""), m_config);
			var path = SaveFixture();
			var folder = CreateFolder("Content");
			var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(folder));
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var bytes = File.ReadAllBytes(path);
			var fields = Inspect().Query<SourceFolderField>().ToList();
			Assert.That(fields.Count, Is.EqualTo(2));
			var input = fields[0].Q<ObjectField>();
			Assert.That(input.objectType, Is.EqualTo(typeof(DefaultAsset)));
			Assert.That(input.allowSceneObjects, Is.False);
			Assert.That(input.bindingPath, Is.Null.Or.Empty);
			Assert.That(input.value, Is.Null);
			Assert.That(fields[0].TryDrop(new Object[] { folder }, false), Is.True);
			Assert.That(fields[0].ApplyPickerResult(""), Is.False);
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));

			Assert.That(fields[0].ApplyPickerResult(AbsolutePath(folder)), Is.True);
			Assert.That(input.value, Is.EqualTo(folder));
			Assert.That(m_config.GroupRules[0].SourceFolderGuid, Is.EqualTo(guid));
			var selected = JsonUtility.ToJson(m_config);
			Assert.That(selected, Is.EqualTo(before.Replace("\"m_sourceFolderGuid\":\"\"", $"\"m_sourceFolderGuid\":\"{guid}\"")));
			dirty = EditorUtility.GetDirtyCount(m_config);
			Assert.That(fields[0].TryDrop(new Object[] { folder }, true), Is.True);
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(fields[1].TryDrop(new Object[] { folder }, true), Is.True);
			Assert.That(m_config.SceneRules[0].SourceFolderGuid, Is.EqualTo(guid));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(selected.Replace("\"missing\"", $"\"{guid}\"")));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			AssetDatabase.SaveAssetIfDirty(m_config);
			Object.DestroyImmediate(m_editor);
			AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
			m_config = AssetDatabase.LoadAssetAtPath<AddressablesAutomationConfig>(path);
			var reopened = Inspect().Query<SourceFolderField>().ToList();
			Assert.That(reopened.Select(field => field.Q<ObjectField>().value), Is.EqualTo(new[] { folder, folder }));
			Assert.That(EditorUtility.IsDirty(m_config), Is.False);
		}

		[Test]
		public void SourceFolder_RejectsFilesPackagesAndAmbiguousDrops_WithoutChangingSetup() {
			var path = SaveFixture();
			var folder = CreateFolder("Content");
			var package = AssetDatabase.LoadAssetAtPath<DefaultAsset>("Packages/com.torproduction.addressables/Editor");
			Assert.That(package, Is.Not.Null);
			var root = Inspect();
			var field = root.Q<SourceFolderField>();
			Assert.That(field.ApplyPickerResult(AbsolutePath(folder)), Is.True);
			AssetDatabase.SaveAssetIfDirty(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var bytes = File.ReadAllBytes(path);
			var before = JsonUtility.ToJson(m_config);
			var addressables = AddressableAssetSettingsDefaultObject.SettingsExists;
			var settingsPath = AddressablesAutomationProjectSettingsStore.SettingsPath;
			var settings = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
			var scenes = EditorBuildSettings.scenes.Select(item => (item.guid, item.path, item.enabled)).ToArray();

			void Reject(Object[] objects, string reason) {
				foreach (var perform in new[] { false, true }) {
					Assert.That(field.TryDrop(objects, perform), Is.False);
					Assert.That(field.Q<HelpBox>().text, Does.Contain(reason));
					Assert.That(field.Q<HelpBox>().style.display.value, Is.EqualTo(DisplayStyle.Flex));
					Assert.That(field.Q<ObjectField>().value, Is.EqualTo(folder));
				}
			}
			Reject(new Object[] { m_config }, "Files");
			Reject(new Object[] { package }, "Packages");
			Reject(new Object[] { folder, package }, "single folder");
			Reject(Array.Empty<Object>(), "single folder");
			Assert.That(field.ApplyPickerResult(AbsolutePath(m_config)), Is.False);
			Assert.That(field.ApplyPickerResult(Application.dataPath + "/../ProjectSettings"), Is.False);
			Assert.That(field.ApplyPickerResult(null), Is.False);
			root.Q<AddressablesAutomationConfigEditor.Diagnostics>().Validate();
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			Assert.That(AddressableAssetSettingsDefaultObject.SettingsExists, Is.EqualTo(addressables));
			Assert.That(File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null, Is.EqualTo(settings));
			Assert.That(EditorBuildSettings.scenes.Select(item => (item.guid, item.path, item.enabled)), Is.EqualTo(scenes));
		}

		[Test]
		public void SourceFolder_LeavingDragRestoresWarning_RejectedDropKeepsReason() {
			SaveFixture();
			var folder = CreateFolder("Content");
			var field = Inspect().Q<SourceFolderField>();
			var warning = field.Q<HelpBox>();
			var missing = warning.text;
			Assert.That(missing, Does.Contain("retained"));
			Assert.That(field.TryDrop(new Object[] { folder }, false), Is.True);
			field.EndDragPreview();
			Assert.That(warning.text, Is.EqualTo(missing));
			Assert.That(m_config.GroupRules[0].SourceFolderGuid, Is.EqualTo(FolderGuid));
			Assert.That(EditorUtility.IsDirty(m_config), Is.False);

			Assert.That(field.TryDrop(new Object[] { folder }, true), Is.True);
			Assert.That(field.TryDrop(new Object[] { m_config }, false), Is.False);
			Assert.That(warning.text, Does.Contain("Files"));
			field.EndDragPreview();
			Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.None));
			Assert.That(field.TryDrop(new Object[] { m_config }, true), Is.False);
			field.EndDragPreview();
			Assert.That(warning.text, Does.Contain("Files"));
			Assert.That(warning.style.display.value, Is.EqualTo(DisplayStyle.Flex));
		}

		[Test]
		public void SourceFolder_SameIdentityPreservesCase_ReplacementSupportsUndoAndRedo() {
			var path = SaveFixture();
			var first = CreateFolder("First");
			var second = CreateFolder("Second");
			var upper = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(first)).ToUpperInvariant();
			var replacement = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(second));
			using (var data = new SerializedObject(m_config)) {
				data.FindProperty(Group + "m_sourceFolderGuid").stringValue = upper;
				data.ApplyModifiedPropertiesWithoutUndo();
			}
			AssetDatabase.SaveAssetIfDirty(m_config);
			var bytes = File.ReadAllBytes(path);
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var field = Inspect().Q<SourceFolderField>();
			Assert.That(field.Q<ObjectField>().value, Is.EqualTo(first));
			Assert.That(field.ApplyPickerResult(AbsolutePath(first)), Is.True);
			Assert.That(field.TryDrop(new Object[] { first }, true), Is.True);
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Undo.IncrementCurrentGroup();
			Assert.That(field.ApplyPickerResult(AbsolutePath(second)), Is.True);
			Undo.FlushUndoRecordObjects();
			var edited = before.Replace(upper, replacement);
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
			Undo.PerformUndo();
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Undo.PerformRedo();
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
		}

		[Test]
		public void SourceFolder_ProtectsPendingEditsAndRejectsStalePickerResults() {
			var path = SaveFixture();
			var first = CreateFolder("First");
			var second = CreateFolder("Second");
			var field = Inspect().Q<SourceFolderField>();
			var data = m_editor.serializedObject;
			var prefix = data.FindProperty(Group + "m_addressPrefix");
			var initial = JsonUtility.ToJson(m_config);
			var originalDirty = EditorUtility.GetDirtyCount(m_config);
			prefix.stringValue = "pending";
			Assert.That(field.TryDrop(new Object[] { first }, true), Is.False);
			Assert.That(field.ApplyPickerResult(AbsolutePath(first)), Is.False);
			Assert.That(field.Q<HelpBox>().text, Does.Contain("Finish"));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(initial));
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(originalDirty));
			Assert.That(data.hasModifiedProperties, Is.True);
			Assert.That(data.ApplyModifiedProperties(), Is.True);
			Assert.That(m_config.GroupRules[0].AddressPrefix, Is.EqualTo("pending"));
			Assert.That(m_config.GroupRules[0].SourceFolderGuid, Is.EqualTo(FolderGuid));
			Assert.That(field.TryDrop(new Object[] { first }, true), Is.True);
			data.FindProperty(Group + "m_addressPrefix").stringValue = "next";
			Assert.That(data.ApplyModifiedProperties(), Is.True);
			var firstGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(first));
			Assert.That(m_config.GroupRules[0].SourceFolderGuid, Is.EqualTo(firstGuid));
			Assert.That(m_config.GroupRules[0].AddressPrefix, Is.EqualTo("next"));

			// A second Inspector changed the same rule while this field still showed First.
			using (var other = new SerializedObject(m_config)) {
				other.FindProperty(Group + "m_sourceFolderGuid").stringValue =
					AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(second));
				Assert.That(other.ApplyModifiedProperties(), Is.True);
			}
			AssetDatabase.SaveAssetIfDirty(m_config);
			var bytes = File.ReadAllBytes(path);
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			Assert.That(field.ApplyPickerResult(AbsolutePath(first)), Is.False);
			Assert.That(field.Q<HelpBox>().text, Does.Contain("rule changed"));
			Assert.That(field.Q<ObjectField>().value, Is.EqualTo(second));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
		}

		private static IEnumerator WaitForBinding(VisualElement root) {
			// UI Toolkit may spread a larger tree over several updates on a cold import.
			// Let the last property bind before editing or undoing earlier properties.
			var lastField = root.Query<PropertyField>().ToList()
				.Single(field => field.bindingPath == "m_dependencySettings.m_destinationGroupName");
			var deadline = EditorApplication.timeSinceStartup + 10;
			while (lastField.Q<TextField>()?.value != "Shared") {
				Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline), "Inspector did not finish binding.");
				yield return null;
			}
			yield return null;
		}

		[UnityTest]
		public IEnumerator SourceFolder_DropUndoRedoAndPanelReattach_KeepDisplayedIdentityCurrent() {
			var path = SaveFixture();
			var folder = CreateFolder("First");
			var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(folder));
			var before = JsonUtility.ToJson(m_config);
			var bytes = File.ReadAllBytes(path);
			var root = Inspect();
			var field = root.Q<SourceFolderField>();
			var input = field.Q<ObjectField>();
			var heading = field.Q<Label>();
			InspectorTestWindow window = null;
			try {
				if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) {
					window = ScriptableObject.CreateInstance<InspectorTestWindow>();
					window.ShowUtility();
					window.rootVisualElement.Add(root);
					root.Bind(m_editor.serializedObject);
					yield return WaitForBinding(root);
				}

				Undo.IncrementCurrentGroup();
				Assert.That(field.TryDrop(new Object[] { folder }, true), Is.True);
				Undo.FlushUndoRecordObjects();
				yield return null;
				var edited = before.Replace(FolderGuid, guid);
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
				Assert.That(input.value, Is.EqualTo(folder));
				Undo.PerformUndo();
				yield return null;
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
				if (window != null) {
					Assert.That(input.value == null, Is.True);
					Assert.That(field.Q<HelpBox>().text, Does.Contain("retained"));
				}
				Undo.PerformRedo();
				yield return null;
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
				Assert.That(input.value, Is.EqualTo(folder));
				var dirty = EditorUtility.GetDirtyCount(m_config);
				var moved = m_fixtureFolder + "/Renamed";
				if (window != null) {
					root.Q<AddressablesAutomationConfigEditor.Diagnostics>().Validate();
					root.RemoveFromHierarchy();
				}
				Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(folder), moved), Is.Empty);
				yield return null;
				yield return null;
				if (window != null) {
					window.rootVisualElement.Add(root);
					yield return null;
					Assert.That(heading.text, Does.Contain(moved));
					var status = root.Q<AddressablesAutomationConfigEditor.Diagnostics>().Q<HelpBox>();
					Assert.That(status.style.display.value, Is.EqualTo(DisplayStyle.None));
				}
				Assert.That(AssetDatabase.DeleteAsset(moved), Is.True);
				yield return null;
				yield return null;
				if (window != null) {
					Assert.That(input.value == null, Is.True);
					Assert.That(field.Q<HelpBox>().text, Does.Contain("retained"));
				}
				Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(edited));
				Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
				Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			} finally {
				if (window != null) {
					root.Unbind();
					window.Close();
				}
			}
		}

		[Test]
		public void SourceFolder_MoveDeleteValidateAndReload_RetainIdentityUntilExplicitRepair() {
			var path = SaveFixture();
			var folder = CreateFolder("Before");
			var field = Inspect().Q<SourceFolderField>();
			Assert.That(field.ApplyPickerResult(AbsolutePath(folder)), Is.True);
			AssetDatabase.SaveAssetIfDirty(m_config);
			var bytes = File.ReadAllBytes(path);
			var before = JsonUtility.ToJson(m_config);
			var dirty = EditorUtility.GetDirtyCount(m_config);
			var moved = m_fixtureFolder + "/After";
			Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(folder), moved), Is.Empty);
			field.Refresh();
			Assert.That(field.Q<Label>().text, Does.Contain(moved));
			Assert.That(AssetDatabase.GetAssetPath(field.Q<ObjectField>().value), Is.EqualTo(moved));
			Assert.That(AssetDatabase.DeleteAsset(moved), Is.True);
			field.Refresh();
			Assert.That(field.Q<ObjectField>().value == null, Is.True);
			Assert.That(field.Q<HelpBox>().text, Does.Contain("retained"));
			Assert.That(field.Query<Button>().ToList().Where(button => button.enabledSelf)
				.Select(button => button.text), Is.EquivalentTo(new[] { "Replace…" }));
			Assert.That(EditorUtility.GetDirtyCount(m_config), Is.EqualTo(dirty));
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));

			Object.DestroyImmediate(m_editor);
			AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
			m_config = AssetDatabase.LoadAssetAtPath<AddressablesAutomationConfig>(path);
			var root = Inspect();
			field = root.Q<SourceFolderField>();
			root.Q<AddressablesAutomationConfigEditor.Diagnostics>().Validate();
			field.Refresh();
			Assert.That(field.Q<HelpBox>().text, Does.Contain("retained"));
			Assert.That(field.ApplyPickerResult(""), Is.False);
			Assert.That(EditorUtility.IsDirty(m_config), Is.False);
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
			// Move a distinct identity to the old path. Creating there can reuse the deleted GUID.
			var repaired = CreateFolder("Replacement");
			var replacementGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(repaired));
			Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(repaired), moved), Is.Empty);
			field.Refresh();
			Assert.That(field.Q<ObjectField>().value == null, Is.True);
			Assert.That(JsonUtility.ToJson(m_config), Is.EqualTo(before));
			Assert.That(field.TryDrop(new Object[] { repaired }, true), Is.True);
			Assert.That(m_config.GroupRules[0].SourceFolderGuid, Is.EqualTo(replacementGuid));
			Assert.That(JsonUtility.ToJson(m_config), Is.Not.EqualTo(before));
		}

		private VisualElement Inspect() {
			m_editor = UnityEditor.Editor.CreateEditor(m_config);
			Assert.That(m_editor, Is.TypeOf<AddressablesAutomationConfigEditor>());
			return m_editor.CreateInspectorGUI();
		}

		private static Foldout Advanced(VisualElement root) {
			return root.Query<Foldout>().ToList().Single(section => section.text == "Advanced (read-only)");
		}

		private sealed class InspectorTestWindow : EditorWindow { }
	}
}
