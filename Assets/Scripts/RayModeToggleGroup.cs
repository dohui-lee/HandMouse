using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;


public class RayModeToggleGroup : MonoBehaviour
{
    public UnityEvent<int> OnToggleValueChanged;
    private void Awake()
    {
        for (int i = 0; i < transform.childCount; i++)
        {
            int index = i;
            transform.GetChild(i).GetComponent<Toggle>().onValueChanged.AddListener(_ => ToggleValueChanged(_, index));
        }
    }

    private void ToggleValueChanged(bool isOn, int index)
    {
        if (isOn == false)
        {
            return;
        }

        OnToggleValueChanged.Invoke(index);
    }
}
