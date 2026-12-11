using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Sits on a rival operator's model next to its Animator and hands the clips' root motion to
    /// RivalOperatorAI on the enemy root (which keeps it on the NavMesh). Added by the AI at runtime if missing.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class RivalOperatorAnimator : MonoBehaviour
    {
        public RivalOperatorAI ai;
        Animator _anim;

        void Awake() => _anim = GetComponent<Animator>();

        void OnAnimatorMove()
        {
            if (ai && ai.isActiveAndEnabled) ai.ApplyRootMotion(_anim.deltaPosition, Time.deltaTime);
        }
    }
}
