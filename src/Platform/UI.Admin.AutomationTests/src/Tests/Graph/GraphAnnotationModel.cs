namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// The model of a graph test that creates one annotation: the subject of
// GraphCreateTests.GraphCreate_NewInTopBar_OpensAnnotationInGraph (GraphCreateTests.json), and the context of
// GraphNodeDetailTests.GraphDetail_DeleteAndUndo_RemovesAndRestoresNode (GraphNodeDetailTests.json), whose Bulk create also
// creates its subject.
public sealed record GraphAnnotationModel(string Annotation);
