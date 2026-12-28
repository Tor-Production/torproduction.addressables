using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace TorProduction.Addressables.Editor {
	internal sealed class SourceFolderField : VisualElement {
		private readonly SerializedObject m_inspector;
		private readonly string m_propertyPath;
		private readonly int m_number;
		private readonly Label m_heading = new Label { enableRichText = false, selection = { isSelectable = true } };
		private readonly ObjectField m_field = new ObjectField("Source Folder") {
			objectType = typeof(DefaultAsset), allowSceneObjects = false
		};
		private readonly Button m_ping;
		private readonly Button m_select;
		private readonly Button m_replace;
		private readonly HelpBox m_warning = new HelpBox("", HelpBoxMessageType.Warning);
		private string m_guid;
		private bool m_previewingDrop;

		internal SourceFolderField(SerializedProperty source, int number) {
			m_inspector = source.serializedObject;
			m_propertyPath = source.propertyPath;
			m_number = number;
			m_heading.style.whiteSpace = WhiteSpace.Normal;
			m_heading.style.unityFontStyleAndWeight = FontStyle.Bold;
			m_heading.style.marginTop = 6;
			Add(m_heading);
			m_field.AddToClassList(BaseField<Object>.alignedFieldUssClassName);
			Add(m_field);
			var actions = new VisualElement { style = { flexDirection = FlexDirection.Row } };
			m_ping = new Button(() => EditorGUIUtility.PingObject(m_field.value)) { text = "Ping" };
			m_select = new Button(() => Selection.activeObject = m_field.value) { text = "Select" };
			m_replace = new Button(PickFolder);
			actions.Add(m_ping);
			actions.Add(m_select);
			actions.Add(m_replace);
			Add(actions);
			Add(m_warning);

			// The standard object selector can send live previews. Use a modal folder picker
			// for the selector and keyboard, and never bind its transient object to the GUID.
			m_field.RegisterCallback<PointerDownEvent>(evt => {
				if (evt.button == 0 && evt.target is VisualElement target &&
				    target.ClassListContains(ObjectField.selectorUssClassName)) {
					evt.StopImmediatePropagation();
					PickFolder();
				}
			}, TrickleDown.TrickleDown);
			m_field.RegisterCallback<NavigationSubmitEvent>(evt => {
				evt.StopImmediatePropagation();
				PickFolder();
			}, TrickleDown.TrickleDown);
			m_field.RegisterValueChangedCallback(_ => Refresh());
			m_field.RegisterCallback<DragUpdatedEvent>(evt => {
				evt.StopImmediatePropagation();
				// Rejected during hover suppresses DragPerform, making a rejected drop
				// indistinguishable from cancellation. Keep its explanation until the next edit.
				DragAndDrop.visualMode = TryDrop(DragAndDrop.objectReferences, false)
					? DragAndDropVisualMode.Link : DragAndDropVisualMode.Generic;
			}, TrickleDown.TrickleDown);
			m_field.RegisterCallback<DragPerformEvent>(evt => {
				evt.StopImmediatePropagation();
				if (TryDrop(DragAndDrop.objectReferences, true)) {
					DragAndDrop.AcceptDrag();
				} else {
					DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
				}
			}, TrickleDown.TrickleDown);
			m_field.RegisterCallback<DragLeaveEvent>(_ => EndDragPreview());
			m_field.RegisterCallback<DragExitedEvent>(_ => EndDragPreview());

			SetSource(source);
			this.TrackPropertyValue(source, SetSource);
		}

		private void SetSource(SerializedProperty source) {
			m_guid = source.stringValue;
			Refresh();
		}

		internal void Refresh() {
			m_previewingDrop = false;
			var path = AddressablesAutomationProjectSettingsStore.IsGuid(m_guid) ? AssetDatabase.GUIDToAssetPath(m_guid) : "";
			var empty = string.IsNullOrEmpty(m_guid);
			var error = empty ? null : FolderError(path);
			var folder = !empty && error == null ? AssetDatabase.LoadAssetAtPath<DefaultAsset>(path) : null;
			var title = empty ? "No source folder" : path;
			if (!empty && folder == null) {
				title = string.IsNullOrEmpty(path) ? "Missing source folder" : $"Unresolved source folder ({path})";
			}
			m_heading.text = $"{m_number}. {title}";
			m_field.SetValueWithoutNotify(folder);
			m_ping.SetEnabled(folder != null);
			m_select.SetEnabled(folder != null);
			m_replace.text = empty ? "Choose…" : "Replace…";
			Warn(!empty && folder == null ? (error ?? "Cannot load the source folder.") +
				" The reference is retained until you use Replace." : null);
		}

		private void PickFolder() {
			var start = m_field.value != null ? AssetDatabase.GetAssetPath(m_field.value) : "Assets";
			ApplyPickerResult(EditorUtility.OpenFolderPanel("Choose Source Folder", start, ""));
		}

		internal bool ApplyPickerResult(string selected) {
			return !string.IsNullOrEmpty(selected) && Assign(FileUtil.GetProjectRelativePath(selected));
		}

		internal bool TryDrop(Object[] objects, bool perform) {
			m_previewingDrop = !perform;
			if (objects.Length != 1 || objects[0] == null) {
				Warn("Drag a single folder from the Project window under Assets.");
				return false;
			}
			var path = AssetDatabase.GetAssetPath(objects[0]);
			if (perform) {
				return Assign(path);
			}
			var error = FolderError(path);
			Warn(error);
			return error == null;
		}

		internal void EndDragPreview() {
			if (m_previewingDrop) {
				Refresh();
			}
		}

		private static string FolderError(string path) {
			if (string.IsNullOrEmpty(path) || !AssetDatabase.AssetPathExists(path)) {
				return "Folder not found. Choose an imported folder under Assets.";
			}
			if (!AddressablesAutomationValidator.IsProjectFolderPath(path)) {
				return "Choose a folder under Assets. Packages and external folders are unsupported.";
			}
			return AssetDatabase.IsValidFolder(path) ? null : "Files are not supported. Choose a folder under Assets.";
		}

		private bool Assign(string path) {
			var error = FolderError(path);
			if (error != null) {
				Warn(error);
				return false;
			}
			var guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
			if (!AddressablesAutomationProjectSettingsStore.IsGuid(guid) || AssetDatabase.GUIDToAssetPath(guid) != path) {
				Warn("Unity cannot resolve this folder. Choose an imported folder under Assets.");
				return false;
			}
			var config = m_inspector.targetObject as AddressablesAutomationConfig;
			if (config == null || config.SchemaVersion != AddressablesAutomationConfig.CurrentSchemaVersion) {
				return false;
			}
			// Unity can apply a whole rule array when another field in it is pending.
			// Don't flush that edit or let its older snapshot overwrite this folder later.
			if (m_inspector.hasModifiedProperties) {
				Warn("Finish the current Inspector edit, then choose the folder again.");
				return false;
			}
			m_inspector.Update();
			var source = m_inspector.FindProperty(m_propertyPath);
			if (source == null || source.stringValue != m_guid) {
				if (source != null) {
					SetSource(source);
				}
				Warn("The rule changed. Check the current source folder and try again.");
				return false;
			}
			if (!string.Equals(guid, m_guid, StringComparison.OrdinalIgnoreCase)) {
				source.stringValue = guid;
				if (!m_inspector.ApplyModifiedProperties()) {
					m_inspector.Update();
					Warn("Unity could not apply the source folder. Check the configuration and try again.");
					return false;
				}
			}
			SetSource(source);
			return true;
		}

		private void Warn(string message) {
			m_warning.text = message ?? "";
			m_warning.style.display = message == null ? DisplayStyle.None : DisplayStyle.Flex;
		}
	}
}
