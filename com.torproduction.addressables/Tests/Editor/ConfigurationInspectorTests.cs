using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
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
					yield return null;
					advanced.value = true;
					var validate = root.Query<Button>().ToList().Single(button => button.text == "Validate Rules");
					using (var submit = NavigationSubmitEvent.GetPooled()) {
						submit.target = validate;
						validate.SendEvent(submit);
					}
					yield return null;
				}
				Assert.That(root.Q<HelpBox>().style.display.value, Is.EqualTo(DisplayStyle.Flex));
				Assert.That(root.Q<HelpBox>().messageType, Is.EqualTo(HelpBoxMessageType.Error));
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
					Assert.That(root.Q<HelpBox>().style.display.value, Is.EqualTo(DisplayStyle.None));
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
