using UnityEngine;
namespace Feat { public class Marker : MonoBehaviour { public int N; [SkipSerialisation] public int Woke; void Awake() { Woke = N; } }
public class Background : MonoBehaviour { void Start() => Debug.Log("FEAT background Start"); int n; void Update() { if (n++ == 0) Debug.Log("FEAT background Update"); } } }
